using ClosedXML.Excel;
using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Models;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Service
{
    public interface IFileService
    {
        Task<FileContent> UploadFile(FileContent model);

        Task<bool> ReindexFileContent(long fileContentId);

        Task<FileContent> GetFileContent(long fileContentId);

        Task<List<FileContent>> GetFileContentByDepartment(long departmentId);

        Task<List<FileContent>> GetFileContentByDateRange(DateTime fromDate,
                                                          DateTime toDate);

        Task<bool> AddFileContentNotes(FileContentNotes model);

        Task<List<FileContentNotes>> GetFileContentNotes(long fileContentId);

        Task<FileSearchResponse> Search(FileSearchRequest request);

        Task<bool> DeleteFiles(List<long> fileContentIds);
    }

    public class FileService : IFileService
    {
        private readonly DataDbContext _DbContext;
        private readonly IFileStorageService _storage;

        public FileService(DataDbContext DbContext, IFileStorageService storage)
        {
            _DbContext = DbContext;
            _storage = storage;
        }



        /// <summary>
        /// Extracts searchable text once, at upload or explicit reindex time.
        /// Search requests read this index and never load document binary data.
        /// </summary>
        private async Task<bool> BuildContentIndex(FileContent file)
        {
            if (file == null) return false;
            var extension = Path.GetExtension(file.FilePath)?.ToLowerInvariant();
            var rows = new List<DocumentContentIndex>();
            var indexedAt = DateTime.UtcNow;

            try
            {
                using (var stream = await OpenDocumentStream(file))
                {
                    if (stream == null) return false;

                    if (extension == ".pdf")
                    {
                        using (var reader = new PdfReader(stream))
                        using (var pdf = new PdfDocument(reader))
                        {
                            file.FilePageCount = pdf.GetNumberOfPages();
                            for (var page = 1; page <= pdf.GetNumberOfPages(); page++)
                            {
                                var text = PdfTextExtractor.GetTextFromPage(pdf.GetPage(page)) ?? string.Empty;
                                if (!string.IsNullOrWhiteSpace(text))
                                    rows.Add(new DocumentContentIndex {
                                        FileContentID = file.FileContentID, DepartmentId = file.DepartmentId,
                                        ContentType = "PDF", Location = "Page " + page,
                                        ExtractedText = text, IndexedDate = indexedAt
                                    });
                            }
                        }
                    }
                    else if (extension == ".xlsx")
                    {
                        using (var workbook = new XLWorkbook(stream))
                        {
                            foreach (var worksheet in workbook.Worksheets)
                            {
                                var values = worksheet.CellsUsed().Select(cell => cell.GetValue<string>())
                                    .Where(value => !string.IsNullOrWhiteSpace(value));
                                var text = string.Join(" ", values);
                                if (!string.IsNullOrWhiteSpace(text))
                                    rows.Add(new DocumentContentIndex {
                                        FileContentID = file.FileContentID, DepartmentId = file.DepartmentId,
                                        ContentType = "Excel", Location = worksheet.Name,
                                        ExtractedText = text, IndexedDate = indexedAt
                                    });
                            }
                        }
                    }
                    else if (extension == ".csv")
                    {
                        using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8, true, 1024, true))
                        {
                            var text = await reader.ReadToEndAsync();
                            if (!string.IsNullOrWhiteSpace(text))
                                rows.Add(new DocumentContentIndex {
                                    FileContentID = file.FileContentID, DepartmentId = file.DepartmentId,
                                    ContentType = "CSV", Location = "CSV",
                                    ExtractedText = text, IndexedDate = indexedAt
                                });
                        }
                    }
                    else
                    {
                        System.Diagnostics.Trace.TraceWarning("Content indexing skipped for unsupported file type " + extension +
                            ", FileContentID " + file.FileContentID);
                        return false;
                    }
                }

                using (var transaction = await _DbContext.Database.BeginTransactionAsync())
                {
                    var oldRows = _DbContext.DocumentContentIndex.Where(x => x.FileContentID == file.FileContentID);
                    _DbContext.DocumentContentIndex.RemoveRange(oldRows);
                    if (rows.Count > 0) await _DbContext.DocumentContentIndex.AddRangeAsync(rows);
                    await _DbContext.SaveChangesAsync();
                    transaction.Commit();
                }
                return rows.Count > 0;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError("Document content indexing failed for FileContentID " + file.FileContentID + ": " + ex);
                return false;
            }
        }

        private async Task<Stream> OpenDocumentStream(FileContent file)
        {
            // New documents are read from private Azure Blob Storage.
            if (!string.IsNullOrWhiteSpace(file.StorageKey))
                return await _storage.OpenReadAsync(file.StorageKey);

            // Backward compatibility while existing SQL varbinary documents are migrated.
            if (file.FileContentData != null && file.FileContentData.Length > 0)
                return new MemoryStream(file.FileContentData, false);

            return null;
        }

        public async Task<bool> ReindexFileContent(long fileContentId)
        {
            var file = await _DbContext.FileContent.FirstOrDefaultAsync(x =>
                x.FileContentID == fileContentId && x.IsDeleted == 0);
            if (file == null) return false;

            // Page count is collected during the same PDF indexing pass.
            return await BuildContentIndex(file);
        }

        private decimal GetFileSizeKB(string fileSize)
        {
            if (!long.TryParse(fileSize, out long bytes))
                return 0;

            return Math.Round((decimal)bytes / 1024, 2);
        }

        // FileContent.CreatedDate values are maintained as India Standard Time
        // wall-clock values for compatibility with existing records. Do not use
        // TimeZoneInfo.Local here: Azure IIS servers may run in UTC while developers
        // run in IST, which would make identical searches return different results.
        private static TimeZoneInfo GetIndiaStandardTimeZone()
        {
            try
            {
                // Windows time-zone ID (the API is hosted on Windows/IIS).
                return TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
            }
            catch (TimeZoneNotFoundException)
            {
                // IANA fallback if this code is ever hosted on Linux.
                return TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
            }
        }

        private static DateTime ToIndiaLocalDateTime(DateTime value)
        {
            var indiaTimeZone = GetIndiaStandardTimeZone();

            if (value.Kind == DateTimeKind.Utc)
                return TimeZoneInfo.ConvertTimeFromUtc(value, indiaTimeZone);

            if (value.Kind == DateTimeKind.Local)
                return TimeZoneInfo.ConvertTime(value, indiaTimeZone);

            // Unspecified values are treated as already being India-local values.
            return DateTime.SpecifyKind(value, DateTimeKind.Unspecified);
        }

        private static DateTime GetIndiaLocalNow()
        {
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, GetIndiaStandardTimeZone());
        }

        public async Task<FileSearchResponse> Search(FileSearchRequest request)
        {
            request.PageNumber = request.PageNumber < 1 ? 1 : request.PageNumber;
            request.PageSize = request.PageSize < 1 ? 20 : Math.Min(request.PageSize, 200);

            IQueryable<FileContent> query = _DbContext.FileContent
                .Where(x => x.IsDeleted == 0);

            if (request.DepartmentIds?.Any() == true)
            {
                query = query.Where(x =>
                    x.DepartmentId.HasValue &&
                    request.DepartmentIds.Contains(x.DepartmentId.Value));
            }

            // Browser date values serialized with a trailing "Z" arrive as UTC.
            // Convert them to IST explicitly because existing CreatedDate values
            // are stored as India-local wall-clock times. This must be independent
            // of the machine timezone (Azure production is configured for UTC).
            DateTime? fromDateIndia = request.FromDate.HasValue
                ? (DateTime?)ToIndiaLocalDateTime(request.FromDate.Value)
                : null;

            DateTime? toDateIndia = request.ToDate.HasValue
                ? (DateTime?)ToIndiaLocalDateTime(request.ToDate.Value)
                : null;

            if (fromDateIndia.HasValue)
            {
                query = query.Where(x =>
                    x.CreatedDate >= fromDateIndia.Value);
            }

            if (toDateIndia.HasValue)
            {
                query = query.Where(x =>
                    x.CreatedDate <= toDateIndia.Value);
            }

            // Search the explicitly selected fields. Multiple selected fields
            // are combined with OR, so a match in any selected field is returned.
            var hasTitleSearch = !string.IsNullOrWhiteSpace(request.FileTitle);
            var hasNotesSearch = !string.IsNullOrWhiteSpace(request.FileNotes);
            var hasContentSearch = !string.IsNullOrWhiteSpace(request.FileContent);

            if (hasTitleSearch || hasNotesSearch || hasContentSearch)
            {
                var titleTerm = (request.FileTitle ?? string.Empty).Trim();
                var notesTerm = (request.FileNotes ?? string.Empty).Trim();
                var contentTerm = (request.FileContent ?? string.Empty).Trim();

                query = query.Where(file =>
                    (hasTitleSearch && file.FileTitle != null && file.FileTitle.Contains(titleTerm)) ||
                    (hasNotesSearch && _DbContext.FileContentNotes.Any(note =>
                        note.FileContentID == file.FileContentID &&
                        note.FileNotes != null &&
                        note.FileNotes.Contains(notesTerm))) ||
                    (hasContentSearch && _DbContext.DocumentContentIndex.Any(index =>
                        index.FileContentID == file.FileContentID &&
                        index.DepartmentId.HasValue &&
                        request.DepartmentIds.Contains(index.DepartmentId.Value) &&
                        index.ExtractedText.Contains(contentTerm)))
                );
            }

            int totalRecords = await query.CountAsync();
            int totalDocumentPages = await query.SumAsync(x => x.FilePageCount ?? 0);

            var files = await
            (
                from file in query
                join dept in _DbContext.Department
                    on file.DepartmentId equals dept.DepartmenId into deptJoin
                from dept in deptJoin.DefaultIfEmpty()
                orderby file.CreatedDate descending
                select new FileSearchItem
                {
                    FileContentID = file.FileContentID,
                    FileTitle = file.FileTitle,
                    DepartmentId = file.DepartmentId,
                    DepartmentName = dept == null ? "" : dept.DepartmentName,
                    FilePageCount = file.FilePageCount,
                    FileSizeKB = Math.Round(
                        Convert.ToDecimal(file.FileSize) / 1024, 2),
                    Createddate = file.CreatedDate
                }
            )
            .Skip((request.PageNumber - 1) * request.PageSize)
            .Take(request.PageSize)
            .ToListAsync();

            return new FileSearchResponse
            {
                TotalRecords = totalRecords,
                TotalDocumentPages = totalDocumentPages,
                TotalPages = (int)Math.Ceiling((double)totalRecords / request.PageSize),
                PageNumber = request.PageNumber,
                PageSize = request.PageSize,
                Files = files
            };
        }

        public async Task<FileContent> UploadFile(FileContent model)
        {
            try
            {
                model.CreatedDate = GetIndiaLocalNow();
                model.IsDeleted = 0;

                _DbContext.FileContent.Add(model);

                await _DbContext.SaveChangesAsync();

                // Keep the HTTP upload request short. Text extraction and indexing
                // are queued by the controller after the database save completes.
                model.ContentIndexingSucceeded = null;
                model.ContentIndexingMessage = "Document uploaded. Search indexing is processing in the background.";
                return model;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError("Document upload failed: " + ex);
                return null;
            }
        }

        public async Task<FileContent> GetFileContent(long fileContentId)
        {
            var file = await _DbContext.FileContent
                .FirstOrDefaultAsync(x =>
                    x.FileContentID == fileContentId &&
                    x.IsDeleted == 0);

            if (file == null)
                return null;

            return file;
        }

        public async Task<List<FileContent>> GetFileContentByDepartment(long departmentId)
        {
            return await _DbContext.FileContent
                .Where(x =>
                    x.DepartmentId == departmentId &&
                    x.IsDeleted == 0)
                .OrderByDescending(x => x.CreatedDate)
                .ToListAsync();
        }

        public async Task<List<FileContent>> GetFileContentByDateRange(
            DateTime fromDate,
            DateTime toDate)
        {
            return await _DbContext.FileContent
                .Where(x =>
                    x.CreatedDate >= fromDate &&
                    x.CreatedDate <= toDate &&
                    x.IsDeleted == 0)
                .OrderByDescending(x => x.CreatedDate)
                .ToListAsync();
        }

        public async Task<bool> AddFileContentNotes(FileContentNotes model)
        {
            try
            {
                model.CreateDate = DateTimeOffset.Now;
                model.IsDeleted = false;

                _DbContext.FileContentNotes.Add(model);

                await _DbContext.SaveChangesAsync();

                return true;
            }
            catch
            {
                return false;
            }
        }

        public async Task<List<FileContentNotes>> GetFileContentNotes(long fileContentId)
        {
            return await _DbContext.FileContentNotes
                .Where(x => x.FileContentID == fileContentId && !x.IsDeleted)
                .OrderByDescending(x => x.CreateDate)
                .ToListAsync();
        }

        public async Task<bool> DeleteFiles(List<long> fileContentIds)
        {
            if (fileContentIds == null || !fileContentIds.Any())
                return false;

            // Load active documents first. Their notes are removed by the configured
            // FileContentNotes -> FileContent cascade when the parent rows are deleted.
            var files = await _DbContext.FileContent
                .Where(x =>
                    fileContentIds.Contains(x.FileContentID) &&
                    x.IsDeleted == 0)
                .ToListAsync();

            if (!files.Any())
                return false;

            var fileIds = files.Select(x => x.FileContentID).ToList();

            // Keep blob keys so physical blob deletion can happen only after the
            // database transaction commits successfully.
            var storageKeys = files
                .Where(x => !string.IsNullOrWhiteSpace(x.StorageKey))
                .Select(x => new { x.FileContentID, x.StorageKey })
                .ToList();

            var strategy = _DbContext.Database.CreateExecutionStrategy();

            try
            {
                await strategy.ExecuteAsync(async () =>
                {
                    using (var transaction = await _DbContext.Database.BeginTransactionAsync())
                    {
                        try
                        {
                            // DocumentContentIndex has no configured cascade FK, so remove
                            // its rows explicitly before deleting the document records.
                            var indexRows = _DbContext.DocumentContentIndex
                                .Where(x => fileIds.Contains(x.FileContentID));
                            _DbContext.DocumentContentIndex.RemoveRange(indexRows);

                            // Explicitly delete dependent notes first. This also works
                            // safely if the deployed database FK was created without
                            // cascade delete, and guarantees notes are physically removed.
                            var noteRows = _DbContext.FileContentNotes
                                .Where(x => fileIds.Contains(x.FileContentID));
                            _DbContext.FileContentNotes.RemoveRange(noteRows);

                            // Physically remove the parent document rows.
                            _DbContext.FileContent.RemoveRange(files);

                            await _DbContext.SaveChangesAsync();
                            await transaction.CommitAsync();
                        }
                        catch
                        {
                            await transaction.RollbackAsync();
                            throw;
                        }
                    }
                });

                // Delete Azure blobs only after the database deletion has committed.
                // A blob failure is logged; it must not pretend the DB deletion failed
                // because the database rows can no longer be restored automatically.
                foreach (var item in storageKeys)
                {
                    try
                    {
                        await _storage.DeleteAsync(item.StorageKey);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Trace.TraceError(
                            "Blob cleanup failed after physical database deletion for FileContentID " +
                            item.FileContentID + ", StorageKey " + item.StorageKey + ": " + ex);
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError(
                    "Physical document deletion failed for FileContentIDs " +
                    string.Join(",", fileIds) + ": " + ex);
                return false;
            }
        }

    }
}