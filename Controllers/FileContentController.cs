using EnterpriseContentOrganizerAPI.Data;
using EnterpriseContentOrganizerAPI.Models;
using EnterpriseContentOrganizerAPI.Service;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Controllers
{
    [ApiController]
    [Authorize]
    public class FileContentController : Controller
    {
        private readonly IFileService _fileService;
        private readonly DataDbContext _db;
        private readonly IDocumentIndexQueue _documentIndexQueue;
        private readonly IFileStorageService _storage;
        private readonly ILogger<FileContentController> _logger;

        public FileContentController(IFileService fileService, DataDbContext db, IDocumentIndexQueue documentIndexQueue, IFileStorageService storage, ILogger<FileContentController> logger)
        {
            _fileService = fileService;
            _db = db;
            _documentIndexQueue = documentIndexQueue;
            _storage = storage;
            _logger = logger;
        }

        [AllowAnonymous]
        [HttpGet]
        [Route("FileContent/IsAlive")]
        public string IsAlive() => "FileContent Controller is up and Running";

        private async Task<long?> GetCurrentLoginAccountId()
        {
            var username = User.FindFirst(ClaimTypes.Name)?.Value
                ?? User.Identity?.Name;

            if (string.IsNullOrWhiteSpace(username))
                return null;

            return await _db.loginAccount
                .Where(x => x.Username == username && x.IsActive == true)
                .Select(x => (long?)x.LoginAccountID)
                .FirstOrDefaultAsync();
        }


        private async Task LogAuditEvent(long userId, long? departmentId, long? documentId,
            string action, string category, string entityType, string entityName, string details)
        {
            try
            {
                var scope = departmentId.HasValue
                    ? await _db.Department.Where(x => x.DepartmenId == departmentId.Value)
                        .Select(x => new { x.EnterpriseId }).FirstOrDefaultAsync()
                    : null;
                if (scope == null) return;
                var actor = await _db.loginAccount.AsNoTracking()
                    .Where(x => x.LoginAccountID == userId)
                    .Select(x => new { x.DisplayName, x.Username }).FirstOrDefaultAsync();
                _db.AuditLogs.Add(new AuditLog {
                    EnterpriseId = scope.EnterpriseId, DepartmentId = departmentId, DocumentId = documentId,
                    ActorLoginAccountId = userId, ActorName = actor?.DisplayName ?? actor?.Username,
                    Action = action, Category = category, EntityType = entityType, EntityName = entityName,
                    Details = details, OccurredUtc = DateTime.UtcNow
                });
                await _db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                // Audit failures must not interrupt a successful document operation.
                _logger.LogError(ex, "Unable to write audit event {AuditAction}.", action);
            }
        }

        private Task<List<long>> GetAccessibleDepartmentIds(long userId)
        {
            return (
                from d in _db.Department
                join e in _db.EnterPrise on d.EnterpriseId equals e.EnterPriseID
                join da in _db.LoginAccountDepartment on d.DepartmenId equals da.DepartmentID
                join ea in _db.LoginAccountEnterPrise on e.EnterPriseID equals ea.EnterPriseID
                where da.LoginAccountID == userId
                      && da.IsActive == true
                      && ea.LoginAccountID == userId
                      && ea.IsActive == true
                      && d.Isactive == true
                      && e.IsActive == 1
                select d.DepartmenId
            ).Distinct().ToListAsync();
        }

        private async Task<bool> CanAccessDepartment(long userId, long departmentId)
        {
            return await (
                from d in _db.Department
                join e in _db.EnterPrise on d.EnterpriseId equals e.EnterPriseID
                join da in _db.LoginAccountDepartment on d.DepartmenId equals da.DepartmentID
                join ea in _db.LoginAccountEnterPrise on e.EnterPriseID equals ea.EnterPriseID
                where d.DepartmenId == departmentId
                      && d.Isactive == true
                      && e.IsActive == 1
                      && da.LoginAccountID == userId
                      && da.IsActive == true
                      && ea.LoginAccountID == userId
                      && ea.IsActive == true
                select d.DepartmenId
            ).AnyAsync();
        }

        private async Task<bool> CanAccessFile(long userId, long fileContentId)
        {
            var departmentId = await _db.FileContent
                .Where(x => x.FileContentID == fileContentId && x.IsDeleted == 0)
                .Select(x => (long?)x.DepartmentId)
                .FirstOrDefaultAsync();

            return departmentId.HasValue &&
                   await CanAccessDepartment(userId, departmentId.Value);
        }

        // Returns the current subscription for an enterprise. The 7-day period after
        // PeriodEndUtc is a read-only grace period: users can sign in and retrieve data,
        // but cannot upload, edit notes, or delete documents.
        private async Task<CustomerSubscription> GetActiveSubscription(long enterpriseId)
        {
            var subscription = await _db.CustomerSubscriptions
                .Where(x => x.EnterpriseId == enterpriseId && x.Status == "Active")
                .OrderByDescending(x => x.PaidUtc)
                .FirstOrDefaultAsync();
            if (subscription != null && !string.IsNullOrWhiteSpace(subscription.PendingPlanCode) &&
                subscription.PendingPlanEffectiveUtc.HasValue &&
                DateTime.UtcNow >= subscription.PendingPlanEffectiveUtc.Value)
            {
                subscription.PlanCode = subscription.PendingPlanCode;
                subscription.StorageGb = subscription.PendingStorageGb ?? subscription.StorageGb;
                subscription.StorageMb = subscription.PendingStorageMb ?? subscription.StorageMb;
                subscription.AmountPaise = subscription.PendingAmountPaise ?? subscription.AmountPaise;
                subscription.PendingPlanCode = null;
                subscription.PendingStorageGb = null;
                subscription.PendingStorageMb = null;
                subscription.PendingAmountPaise = null;
                subscription.PendingPlanEffectiveUtc = null;
                await _db.SaveChangesAsync();
            }
            return subscription;
        }

        private IActionResult SubscriptionWriteBlocked(CustomerSubscription subscription)
        {
            if (subscription == null || !subscription.PeriodEndUtc.HasValue)
                return StatusCode(402, new { code = "subscription_required", message = "An active DocFlexly subscription is required to make changes." });

            var nowUtc = DateTime.UtcNow;
            if (nowUtc >= subscription.PeriodEndUtc.Value)
            {
                var graceEndUtc = subscription.PeriodEndUtc.Value.AddDays(7);
                if (nowUtc < graceEndUtc)
                    return StatusCode(402, new { code = "subscription_read_only", message = "Your subscription has expired. Your organization is in the 7-day read-only grace period. Renew to upload, edit, or delete documents." });

                return StatusCode(402, new { code = "subscription_expired", message = "Your subscription and 7-day grace period have expired. Renew to continue making changes." });
            }

            return null;
        }

        private static object EmptySearchResult(int pageNumber, int pageSize)
        {
            pageNumber = pageNumber < 1 ? 1 : pageNumber;
            pageSize = pageSize < 1 ? 20 : pageSize;
            return new
            {
                TotalRecords = 0,
                TotalDocumentPages = 0,
                PageNumber = pageNumber,
                PageSize = pageSize,
                TotalPages = 0,
                Files = new List<object>()
            };
        }

        [HttpPost]
        [Route("FileContent/Search")]
        public async Task<IActionResult> Search([FromBody] FileSearchRequest request)
        {
            if (request == null) return BadRequest("Search criteria are required.");

            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();

            var allowedIds = await GetAccessibleDepartmentIds(userId.Value);
            if (allowedIds.Count == 0)
                return Ok(EmptySearchResult(request.PageNumber, request.PageSize));

            // A caller can narrow the search, but cannot add department IDs.
            var requestedIds = request.DepartmentIds;
            request.DepartmentIds = requestedIds == null || requestedIds.Count == 0
                ? allowedIds
                : requestedIds.Intersect(allowedIds).Distinct().ToList();

            if (request.DepartmentIds.Count == 0)
                return Ok(EmptySearchResult(request.PageNumber, request.PageSize));

            var searchResult = await _fileService.Search(request);

            // Record one search event for enterprise analytics. A multi-department
            // search is one search event, not one event per department.
            try
            {
                var departmentScope = await _db.Department
                    .Where(d => request.DepartmentIds.Contains(d.DepartmenId) && d.Isactive == true)
                    .Select(d => new { d.DepartmenId, d.EnterpriseId })
                    .ToListAsync();

                var enterpriseIds = departmentScope.Select(d => d.EnterpriseId).Distinct().ToList();
                if (enterpriseIds.Count == 1)
                {
                    var searchTerm = !string.IsNullOrWhiteSpace(request.FileTitle)
                        ? request.FileTitle
                        : !string.IsNullOrWhiteSpace(request.FileNotes)
                            ? request.FileNotes
                            : request.FileContent;
                    var selectedSearchTypes = new List<string>();
                    if (!string.IsNullOrWhiteSpace(request.FileTitle)) selectedSearchTypes.Add("Title");
                    if (!string.IsNullOrWhiteSpace(request.FileNotes)) selectedSearchTypes.Add("Notes");
                    if (!string.IsNullOrWhiteSpace(request.FileContent)) selectedSearchTypes.Add("Content");
                    var searchType = string.Join("+", selectedSearchTypes);

                    var totalMatches = searchResult?.TotalRecords ?? 0;
                    _db.DocumentSearchHistory.Add(new DocumentSearchHistory
                    {
                        EnterpriseID = enterpriseIds[0],
                        DepartmentID = departmentScope.Count == 1 ? (long?)departmentScope[0].DepartmenId : null,
                        UserID = userId.Value,
                        SearchTerm = string.IsNullOrWhiteSpace(searchTerm)
                            ? null : searchTerm.Trim().Substring(0, Math.Min(searchTerm.Trim().Length, 500)),
                        SearchType = searchType,
                        ResultCount = totalMatches,
                        IsSuccessful = totalMatches > 0,
                        SearchDate = DateTime.UtcNow
                    });
                    await _db.SaveChangesAsync();
                }
            }
            catch (Exception ex)
            {
                // Analytics must never make a document search fail.
                System.Diagnostics.Trace.TraceError("Document search analytics logging failed: " + ex);
            }

            return Ok(searchResult);
        }

        [HttpPost]
        [Route("FileContent/Upload")]
        [RequestSizeLimit(1080033280)]
        [RequestFormLimits(MultipartBodyLengthLimit = 1080033280)]
        public async Task<IActionResult> Upload([FromForm] FileUploadRequest model)
        {
            const long maxSingleFileBytes = 1024L * 1024L * 1024L;
            if (model == null || model.File == null || model.File.Length == 0)
                return BadRequest("Please select a file.");

            if (model.File.Length > maxSingleFileBytes)
                return StatusCode(413, new { code = "file_too_large", message = "Each document can be up to 1 GB. Please choose a smaller file." });

            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();

            if (!await CanAccessDepartment(userId.Value, model.DepartmentId))
                return Forbid();

            // Enforce subscription status and storage quota for every customer upload.
            // Missing subscription must fail closed; otherwise an organization could bypass
            // the quota simply by having no matching Active subscription row.
            var enterpriseId = await _db.Department.Where(d => d.DepartmenId == model.DepartmentId)
                .Select(d => (long?)d.EnterpriseId).FirstOrDefaultAsync();
            if (!enterpriseId.HasValue)
                return StatusCode(402, new { code = "subscription_required", message = "A valid enterprise subscription is required to upload documents." });

            var subscription = await GetActiveSubscription(enterpriseId.Value);
            var writeBlocked = SubscriptionWriteBlocked(subscription);
            if (writeBlocked != null) return writeBlocked;

            var existingSizes = await (from f in _db.FileContent
                                       join d in _db.Department on f.DepartmentId equals d.DepartmenId
                                       where d.EnterpriseId == enterpriseId.Value && f.IsDeleted == 0
                                       select f.FileSize).ToListAsync();
            long usedBytes = 0;
            foreach (var size in existingSizes)
            {
                long parsed;
                if (long.TryParse(size, out parsed) && parsed > 0)
                    usedBytes = usedBytes > long.MaxValue - parsed ? long.MaxValue : usedBytes + parsed;
            }
            var allowedBytes = subscription.StorageMb > 0
                ? (long)subscription.StorageMb * 1024L * 1024L
                : (long)subscription.StorageGb * 1024L * 1024L * 1024L;
            var storageLabel = subscription.StorageMb > 0
                ? subscription.StorageMb + " MB"
                : subscription.StorageGb + " GB";
            if (usedBytes > allowedBytes || model.File.Length > allowedBytes - usedBytes)
                return StatusCode(413, new { code = "storage_quota_exceeded", message = "This upload would exceed your organization's " + storageLabel + " storage plan." });

            // Stream directly to private Azure Blob Storage. The document binary is
            // never materialised as a large byte[] in the API process or SQL Server.
            var safeExtension = Path.GetExtension(model.File.FileName);
            var storageKey = "enterprise-" + enterpriseId.Value + "/department-" +
                model.DepartmentId + "/" + Guid.NewGuid().ToString("N") + safeExtension.ToLowerInvariant();
            try
            {
                using (var input = model.File.OpenReadStream())
                    await _storage.UploadAsync(input, storageKey, model.File.ContentType);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Azure Blob upload failed for department {DepartmentId}, file {FileName}, size {FileSizeBytes}.", model.DepartmentId, Path.GetFileName(model.File.FileName), model.File.Length);
                return StatusCode(502, new { code = "blob_upload_failed", message = "The document could not be stored. Please try again." });
            }

            var file = new FileContent
            {
                FileTitle = model.FileTitle,
                FileContentData = null,
                FilePath = Path.GetFileName(model.File.FileName),
                StorageKey = storageKey,
                FilePageCount = null,
                FileSize = model.File.Length.ToString(),
                Createdby = model.Createdby,
                DepartmentId = model.DepartmentId,
                FileStatus = model.FileStatus,
                IsDeleted = 0
            };

            file.CurrentVersionCreatedBy = await GetActorDisplayName(userId.Value);
            file.CurrentVersionCreatedUtc = DateTime.UtcNow;

            var savedFile = await _fileService.UploadFile(file);
            if (savedFile == null)
            {
                await _storage.DeleteAsync(storageKey);
                return StatusCode(500, new { code = "upload_save_failed", message = "The document could not be saved. Please try again." });
            }

            await LogAuditEvent(userId.Value, savedFile.DepartmentId, savedFile.FileContentID,
                "Upload", "Document", "Document", savedFile.FileTitle, "Document uploaded to department.");

            // Queue only the database ID; never return the binary document to Angular.
            _documentIndexQueue.Enqueue(savedFile.FileContentID);

            return Ok(new
            {
                FileContentID = savedFile.FileContentID,
                FileTitle = savedFile.FileTitle,
                FilePath = savedFile.FilePath,
                FileSize = savedFile.FileSize,
                FilePageCount = savedFile.FilePageCount,
                DepartmentId = savedFile.DepartmentId,
                CreatedDate = savedFile.CreatedDate,
                ContentIndexingStatus = "Queued",
                ContentIndexingMessage = "Document uploaded successfully. Search indexing is processing in the background."
            });
        }

        [HttpPost]
        [Route("FileContent/ReindexContent/{fileContentId:long}")]
        public async Task<IActionResult> ReindexContent(long fileContentId)
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();
            if (!await CanAccessFile(userId.Value, fileContentId)) return Forbid();

            var indexed = await _fileService.ReindexFileContent(fileContentId);
            if (!indexed)
                return Ok(new { Success = false, Message = "No searchable text was extracted. The document may be scanned, unsupported, or empty." });

            return Ok(new { Success = true, Message = "Document content index rebuilt successfully." });
        }

        [HttpPost]
        [Route("FileContent/ExtractInsights/{fileContentId:long}")]
        public async Task<IActionResult> ExtractInsights(long fileContentId)
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();
            if (!await CanAccessFile(userId.Value, fileContentId)) return Forbid();

            var file = await _db.FileContent
                .FirstOrDefaultAsync(x => x.FileContentID == fileContentId && x.IsDeleted == 0);
            if (file == null) return NotFound("Document not found.");
            if (!string.Equals(Path.GetExtension(file.FilePath), ".pdf", StringComparison.OrdinalIgnoreCase))
                return BadRequest("Document Insights currently supports PDF files only.");

            try
            {
                var pageTexts = new List<string>();
                Stream documentStream = !string.IsNullOrWhiteSpace(file.StorageKey)
                    ? await _storage.OpenReadAsync(file.StorageKey)
                    : new MemoryStream(file.FileContentData ?? new byte[0], false);
                using (documentStream)
                using (var reader = new PdfReader(documentStream))
                using (var pdf = new PdfDocument(reader))
                {
                    for (var page = 1; page <= pdf.GetNumberOfPages(); page++)
                        pageTexts.Add(PdfTextExtractor.GetTextFromPage(pdf.GetPage(page)) ?? string.Empty);
                }

                var text = string.Join("\n", pageTexts);
                var meaningfulChars = Regex.Replace(text ?? string.Empty, @"\s", string.Empty).Length;
                var pagesWithText = pageTexts.Count(x => Regex.Replace(x ?? string.Empty, @"\s", string.Empty).Length >= 10);
                var totalPages = pageTexts.Count;
                var isSearchable = meaningfulChars >= 20;
                var nonSearchablePages = Enumerable.Range(1, pageTexts.Count)
                    .Where(i => Regex.Replace(pageTexts[i - 1] ?? string.Empty, @"\s", string.Empty).Length < 10)
                    .ToList();

                if (!isSearchable)
                {
                    return Ok(new
                    {
                        IsSearchable = false,
                        Status = "NotSearchable",
                        Message = "This PDF does not contain extractable text. It may have been created from scanned pages or images. Run OCR to make its contents searchable and enable Document Insights.",
                        TotalPages = totalPages,
                        PagesWithText = pagesWithText,
                        PagesWithoutText = totalPages,
                        NonSearchablePages = nonSearchablePages,
                        ExtractedCharacterCount = meaningfulChars,
                        ExtractedText = string.Empty,
                        ImportantInformation = new List<object>(),
                        KeyPoints = new List<string>()
                    });
                }

                var normalized = Regex.Replace(text, @"[ \t]+", " ").Trim();
                var information = new List<object>();
                Action<string, string> addMatches = (label, pattern) =>
                {
                    var matches = Regex.Matches(normalized, pattern, RegexOptions.IgnoreCase)
                        .Cast<Match>().Select(m => m.Value.Trim()).Where(v => v.Length > 0)
                        .Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToList();
                    if (matches.Count > 0) information.Add(new { Label = label, Values = matches });
                };
                addMatches("Email addresses", @"[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}");
                addMatches("Dates", @"\b(?:\d{1,2}[/-]\d{1,2}[/-]\d{2,4}|\d{4}[/-]\d{1,2}[/-]\d{1,2}|\d{1,2}\s+(?:Jan(?:uary)?|Feb(?:ruary)?|Mar(?:ch)?|Apr(?:il)?|May|Jun(?:e)?|Jul(?:y)?|Aug(?:ust)?|Sep(?:tember)?|Oct(?:ober)?|Nov(?:ember)?|Dec(?:ember)?)\s+\d{2,4})\b");
                addMatches("Phone numbers", @"(?<!\w)(?:\+?\d{1,3}[ -]?)?(?:\d[ -]?){8,12}\d(?!\w)");
                addMatches("Amounts", @"(?:₹|INR|Rs\.?|USD|\$|EUR|€)\s?\d[\d,]*(?:\.\d{1,2})?");
                addMatches("Reference numbers", @"\b(?:ref(?:erence)?|invoice|PO|order|agreement|contract)\s*(?:no\.?|number|#|:)?\s*[A-Z0-9/-]{3,}\b");

                var keyPoints = normalized.Split(new[] { '.', '?', '!' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Trim()).Where(x => x.Length >= 45 && x.Length <= 350)
                    .Where(x => Regex.IsMatch(x, @"\b(shall|must|required|payment|due|expiry|expire|renew|terminate|termination|amount|total|effective|valid|liable|responsible|deliver|deadline)\b", RegexOptions.IgnoreCase))
                    .Distinct().Take(12).ToList();

                return Ok(new
                {
                    IsSearchable = true,
                    Status = pagesWithText == totalPages ? "Searchable" : "PartiallySearchable",
                    Message = pagesWithText == totalPages
                        ? "Text was extracted successfully from this PDF."
                        : "Some pages do not contain extractable text. These may be scanned images and may require OCR.",
                    TotalPages = totalPages,
                    PagesWithText = pagesWithText,
                    PagesWithoutText = totalPages - pagesWithText,
                    NonSearchablePages = nonSearchablePages,
                    ExtractedCharacterCount = meaningfulChars,
                    ExtractedText = normalized.Length > 12000 ? normalized.Substring(0, 12000) : normalized,
                    ImportantInformation = information,
                    KeyPoints = keyPoints
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError("PDF insights extraction failed: " + ex);
                return BadRequest("The PDF could not be read. It may be password-protected, damaged, or unsupported.");
            }
        }

        [HttpGet]
        [Route("FileContent/Get/{fileContentId:long}")]
        public async Task<IActionResult> GetFileContent(long fileContentId)
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();
            if (!await CanAccessFile(userId.Value, fileContentId)) return Forbid();

            var file = await _fileService.GetFileContent(fileContentId);
            if (file == null)
            {
                return NotFound();
            }

            await LogAuditEvent(userId.Value, file.DepartmentId, file.FileContentID,
                "View", "Document", "Document", file.FileTitle, "Document opened for viewing.");

            return Ok(new
            {
                FileContentID = file.FileContentID,
                FileTitle = file.FileTitle,
                FilePath = file.FilePath,
                FileSize = file.FileSize,
                FilePageCount = file.FilePageCount,
                DepartmentId = file.DepartmentId,
                CreatedDate = file.CreatedDate,
                HasContent = !string.IsNullOrWhiteSpace(file.StorageKey) || file.FileContentData != null
            });
        }

        [HttpGet]
        [Route("FileContent/Download/{fileContentId:long}")]
        public async Task<IActionResult> Download(long fileContentId)
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();
            if (!await CanAccessFile(userId.Value, fileContentId)) return Forbid();

            var file = await _fileService.GetFileContent(fileContentId);
            if (file == null) return NotFound();

            Stream stream = !string.IsNullOrWhiteSpace(file.StorageKey)
                ? await _storage.OpenReadAsync(file.StorageKey)
                : (Stream)new MemoryStream(file.FileContentData ?? new byte[0], false);

            var contentType = "application/octet-stream";
            var extension = Path.GetExtension(file.FilePath)?.ToLowerInvariant();
            if (extension == ".pdf") contentType = "application/pdf";
            else if (extension == ".xlsx") contentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
            else if (extension == ".xls") contentType = "application/vnd.ms-excel";
            else if (extension == ".csv") contentType = "text/csv";

            await LogAuditEvent(userId.Value, file.DepartmentId, file.FileContentID,
                "Download", "Document", "Document", file.FileTitle, "Document downloaded.");

            return File(stream, contentType, file.FilePath, enableRangeProcessing: true);
        }

        [HttpGet]
        [Route("FileContent/GetByDepartment/{departmentId:long}")]
        public async Task<IActionResult> GetByDepartment(
            long departmentId, int pageNumber = 1, int pageSize = 20)
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();
            if (!await CanAccessDepartment(userId.Value, departmentId)) return Forbid();

            var request = new FileSearchRequest
            {
                DepartmentIds = new List<long> { departmentId },
                PageNumber = pageNumber,
                PageSize = pageSize
            };

            return Ok(await _fileService.Search(request));
        }

        [HttpGet]
        [Route("FileContent/GetByDateRange")]
        public async Task<IActionResult> GetByDateRange(
            DateTime fromDate, DateTime toDate,
            int pageNumber = 1, int pageSize = 20)
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();

            var allowedIds = await GetAccessibleDepartmentIds(userId.Value);
            if (allowedIds.Count == 0)
                return Ok(EmptySearchResult(pageNumber, pageSize));

            var request = new FileSearchRequest
            {
                DepartmentIds = allowedIds,
                FromDate = fromDate,
                ToDate = toDate,
                PageNumber = pageNumber,
                PageSize = pageSize
            };

            return Ok(await _fileService.Search(request));
        }

        [HttpPost]
        [Route("FileContent/AddNotes")]
        public async Task<IActionResult> AddNotes([FromBody] FileContentNotes model)
        {
            if (model == null) return BadRequest("Note details are required.");

            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();
            if (!await CanAccessFile(userId.Value, model.FileContentID)) return Forbid();

            var enterpriseId = await (from f in _db.FileContent
                                      join d in _db.Department on f.DepartmentId equals d.DepartmenId
                                      where f.FileContentID == model.FileContentID && f.IsDeleted == 0
                                      select (long?)d.EnterpriseId).FirstOrDefaultAsync();
            if (!enterpriseId.HasValue) return NotFound();
            var writeBlocked = SubscriptionWriteBlocked(await GetActiveSubscription(enterpriseId.Value));
            if (writeBlocked != null) return writeBlocked;

            // Resolve the author from the authenticated account; never trust a client-supplied name.
            var account = await _db.loginAccount
                .Where(x => x.LoginAccountID == userId.Value)
                .Select(x => new { x.DisplayName, x.Username })
                .FirstOrDefaultAsync();

            model.CreatedBy = !string.IsNullOrWhiteSpace(account?.DisplayName)
                ? account.DisplayName.Trim()
                : account?.Username ?? "User";
            model.CreatedByLoginAccountID = userId.Value;

            var result = await _fileService.AddFileContentNotes(model);
            return result ? Ok(result) : StatusCode(500, "Unable to save notes.");
        }

        [HttpGet]
        [Route("FileContent/GetNotes/{fileContentId:long}")]
        public async Task<IActionResult> GetNotes(long fileContentId)
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();
            if (!await CanAccessFile(userId.Value, fileContentId)) return Forbid();

            var account = await _db.loginAccount
                .Where(x => x.LoginAccountID == userId.Value)
                .Select(x => new { x.IsSuperAdmin })
                .FirstOrDefaultAsync();
            var isAdministrator = account?.IsSuperAdmin == true;
            var notes = await _fileService.GetFileContentNotes(fileContentId);
            return Ok(notes.Select(note => new
            {
                note.FileContentNotesID,
                note.FileContentID,
                note.FileNotes,
                note.CreatedBy,
                note.CreateDate,
                CanDelete = isAdministrator || note.CreatedByLoginAccountID == userId.Value
            }));
        }

        [HttpDelete]
        [Route("FileContent/DeleteNote/{noteId:long}")]
        public async Task<IActionResult> DeleteNote(long noteId)
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();

            var note = await _db.FileContentNotes
                .FirstOrDefaultAsync(x => x.FileContentNotesID == noteId && !x.IsDeleted);
            if (note == null) return NotFound(new { message = "Note not found." });
            if (!await CanAccessFile(userId.Value, note.FileContentID)) return Forbid();

            var account = await _db.loginAccount
                .Where(x => x.LoginAccountID == userId.Value)
                .Select(x => new { x.IsSuperAdmin })
                .FirstOrDefaultAsync();
            var isAdministrator = account?.IsSuperAdmin == true;
            if (!isAdministrator && note.CreatedByLoginAccountID != userId.Value)
                return Forbid();

            var enterpriseId = await (from f in _db.FileContent
                                      join d in _db.Department on f.DepartmentId equals d.DepartmenId
                                      where f.FileContentID == note.FileContentID && f.IsDeleted == 0
                                      select (long?)d.EnterpriseId).FirstOrDefaultAsync();
            if (!enterpriseId.HasValue) return NotFound();
            var writeBlocked = SubscriptionWriteBlocked(await GetActiveSubscription(enterpriseId.Value));
            if (writeBlocked != null) return writeBlocked;

            note.IsDeleted = true;
            note.DeletedByLoginAccountID = userId.Value;
            note.DeletedDate = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync();
            return Ok(new { success = true, noteId });
        }


        private async Task<string> GetActorDisplayName(long userId)
        {
            return await _db.loginAccount.AsNoTracking().Where(x => x.LoginAccountID == userId)
                .Select(x => x.DisplayName ?? x.Username).FirstOrDefaultAsync();
        }

        // Archive the pre-change current document. Version retention is user-managed; never prune automatically.
        private async Task<List<string>> ArchiveCurrentVersion(long userId, FileContent record, long enterpriseId)
        {
            var key = record.StorageKey;
            if (string.IsNullOrWhiteSpace(key) && record.FileContentData != null && record.FileContentData.Length > 0)
            {
                key = "enterprise-" + enterpriseId + "/department-" + record.DepartmentId + "/" + Guid.NewGuid().ToString("N") + Path.GetExtension(record.FilePath);
                using (var stream = new MemoryStream(record.FileContentData, false))
                    await _storage.UploadAsync(stream, key, "application/octet-stream");
            }
            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException("The current document binary is unavailable, so a restorable version cannot be created.");

            var version = record.CurrentVersionNumber < 1 ? 1 : record.CurrentVersionNumber;
            _db.DocumentVersions.Add(new DocumentVersion {
                FileContentID = record.FileContentID, VersionNumber = version, StorageKey = key,
                FilePath = record.FilePath, FileSize = record.FileSize, FilePageCount = record.FilePageCount,
                CreatedByLoginAccountID = userId, CreatedBy = record.CurrentVersionCreatedBy ?? await GetActorDisplayName(userId), CreatedUtc = record.CurrentVersionCreatedUtc ?? record.CreatedDate
            });
            await _db.SaveChangesAsync();

            return new List<string>();
        }

        private async Task CleanupVersionBlobs(IEnumerable<string> keys)
        {
            foreach (var key in keys ?? Enumerable.Empty<string>())
                try { await _storage.DeleteAsync(key); }
                catch (Exception ex) { _logger.LogWarning(ex, "Document version blob cleanup failed for {StorageKey}.", key); }
        }

        [HttpGet]
        [Route("FileContent/VersionHistory/{fileContentId:long}")]
        public async Task<IActionResult> VersionHistory(long fileContentId)
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();
            if (!await CanAccessFile(userId.Value, fileContentId)) return Forbid();
            var current = await _db.FileContent.AsNoTracking().FirstOrDefaultAsync(x => x.FileContentID == fileContentId && x.IsDeleted == 0);
            if (current == null) return NotFound();
            var history = await _db.DocumentVersions.AsNoTracking().Where(x => x.FileContentID == fileContentId)
                .OrderByDescending(x => x.VersionNumber).Select(x => new {
                    VersionNumber = x.VersionNumber, IsCurrent = false,
                    IsOriginal = x.VersionNumber == 1, IsUpdated = x.VersionNumber > 1,
                    CanDelete = x.VersionNumber > 1, x.FilePath, x.FileSize,
                    x.FilePageCount, x.CreatedBy, x.CreatedUtc, CanRestore = !string.IsNullOrWhiteSpace(x.StorageKey)
                }).ToListAsync();
            var currentVersionNumber = current.CurrentVersionNumber < 1 ? 1 : current.CurrentVersionNumber;
            return Ok(new[] { new {
                VersionNumber = currentVersionNumber, IsCurrent = true,
                IsOriginal = currentVersionNumber == 1, IsUpdated = currentVersionNumber > 1,
                CanDelete = currentVersionNumber > 1, current.FilePath, current.FileSize, current.FilePageCount,
                CreatedBy = current.CurrentVersionCreatedBy, CreatedUtc = current.CurrentVersionCreatedUtc ?? current.CreatedDate, CanRestore = !string.IsNullOrWhiteSpace(current.StorageKey)
            }}.Concat(history).OrderByDescending(x => x.VersionNumber));
        }

        [HttpGet]
        [Route("FileContent/VersionHistory/Download/{fileContentId:long}/{versionNumber:int}")]
        public async Task<IActionResult> DownloadVersion(long fileContentId, int versionNumber)
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();
            if (!await CanAccessFile(userId.Value, fileContentId)) return Forbid();

            var current = await _db.FileContent.AsNoTracking()
                .FirstOrDefaultAsync(x => x.FileContentID == fileContentId && x.IsDeleted == 0);
            if (current == null) return NotFound();

            Stream stream;
            string filePath;
            string storageKey;
            if (versionNumber == (current.CurrentVersionNumber < 1 ? 1 : current.CurrentVersionNumber))
            {
                filePath = current.FilePath;
                storageKey = current.StorageKey;
                stream = !string.IsNullOrWhiteSpace(storageKey)
                    ? await _storage.OpenReadAsync(storageKey)
                    : (Stream)new MemoryStream(current.FileContentData ?? Array.Empty<byte>(), false);
            }
            else
            {
                var version = await _db.DocumentVersions.AsNoTracking().FirstOrDefaultAsync(x =>
                    x.FileContentID == fileContentId && x.VersionNumber == versionNumber);
                if (version == null || string.IsNullOrWhiteSpace(version.StorageKey))
                    return NotFound(new { message = "That document version is no longer available." });
                filePath = version.FilePath;
                stream = await _storage.OpenReadAsync(version.StorageKey);
            }

            var contentType = "application/octet-stream";
            var extension = Path.GetExtension(filePath)?.ToLowerInvariant();
            if (extension == ".pdf") contentType = "application/pdf";
            else if (extension == ".xlsx") contentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
            else if (extension == ".xls") contentType = "application/vnd.ms-excel";

            return File(stream, contentType, Path.GetFileName(filePath), enableRangeProcessing: true);
        }

        [HttpPost]
        [Route("FileContent/RestoreVersion/{fileContentId:long}/{versionNumber:int}")]
        public async Task<IActionResult> RestoreVersion(long fileContentId, int versionNumber)
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();
            if (!await CanAccessFile(userId.Value, fileContentId)) return Forbid();
            var record = await _db.FileContent.FirstOrDefaultAsync(x => x.FileContentID == fileContentId && x.IsDeleted == 0);
            if (record == null) return NotFound();
            var enterpriseId = await _db.Department.Where(d => d.DepartmenId == record.DepartmentId && d.Isactive == true)
                .Select(d => (long?)d.EnterpriseId).FirstOrDefaultAsync();
            if (!enterpriseId.HasValue) return Forbid();
            var blocked = SubscriptionWriteBlocked(await GetActiveSubscription(enterpriseId.Value));
            if (blocked != null) return blocked;

            var target = await _db.DocumentVersions.FirstOrDefaultAsync(x =>
                x.FileContentID == fileContentId && x.VersionNumber == versionNumber);
            if (target == null || string.IsNullOrWhiteSpace(target.StorageKey))
                return NotFound(new { message = "That document version is no longer available." });

            // Restore creates a new current snapshot from the selected saved copy.
            // Keep the selected history row and archive the version that was current before
            // the restore so no saved version is removed as a side effect.
            var archivedVersionCount = await _db.DocumentVersions.CountAsync(x => x.FileContentID == fileContentId);
            if (archivedVersionCount + 1 >= 5)
                return Conflict(new { code = "version_limit_reached", message = "This document already has 5 versions (the original copy plus 4 updates). Delete an older updated version from Version History before restoring. The original copy cannot be deleted." });

            var highestVersionNumber = await _db.DocumentVersions
                .Where(x => x.FileContentID == fileContentId)
                .Select(x => (int?)x.VersionNumber)
                .MaxAsync() ?? 1;
            var newCurrentVersionNumber = Math.Max(
                Math.Max(1, record.CurrentVersionNumber),
                highestVersionNumber) + 1;

            await using (var transaction = await _db.Database.BeginTransactionAsync())
            {
                await ArchiveCurrentVersion(userId.Value, record, enterpriseId.Value);

                record.StorageKey = target.StorageKey;
                record.FilePath = target.FilePath;
                record.FileSize = target.FileSize;
                record.FilePageCount = target.FilePageCount;
                record.FileContentData = null;
                record.CurrentVersionNumber = newCurrentVersionNumber;
                record.CurrentVersionCreatedBy = await GetActorDisplayName(userId.Value);
                record.CurrentVersionCreatedUtc = DateTime.UtcNow;

                await _db.SaveChangesAsync();
                await transaction.CommitAsync();
            }

            await LogAuditEvent(userId.Value, record.DepartmentId, record.FileContentID,
                "VersionRestore", "Document", "Document", record.FileTitle,
                "Restored version " + versionNumber + " as new current version " + record.CurrentVersionNumber + ". Previous and selected versions were retained in history.");
            _documentIndexQueue.Enqueue(fileContentId);
            return Ok(new { Success = true, CurrentVersionNumber = record.CurrentVersionNumber,
                Message = "Document version restored successfully. The selected version and previous current version were retained in history." });
        }

        [HttpDelete]
        [Route("FileContent/VersionHistory/{fileContentId:long}/{versionNumber:int}")]
        public async Task<IActionResult> DeleteVersion(long fileContentId, int versionNumber)
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();
            if (!await CanAccessFile(userId.Value, fileContentId)) return Forbid();

            var record = await _db.FileContent.FirstOrDefaultAsync(x =>
                x.FileContentID == fileContentId && x.IsDeleted == 0);
            if (record == null) return NotFound();

            var enterpriseId = await _db.Department.Where(d =>
                    d.DepartmenId == record.DepartmentId && d.Isactive == true)
                .Select(d => (long?)d.EnterpriseId).FirstOrDefaultAsync();
            if (!enterpriseId.HasValue) return Forbid();
            var blocked = SubscriptionWriteBlocked(await GetActiveSubscription(enterpriseId.Value));
            if (blocked != null) return blocked;

            var currentVersionNumber = record.CurrentVersionNumber < 1 ? 1 : record.CurrentVersionNumber;
            if (versionNumber == 1)
                return BadRequest(new { code = "original_version_protected", message = "The original document copy is protected and cannot be deleted." });

            string storageKeyToCleanup = null;
            int? promotedVersionNumber = null;
            var executionStrategy = _db.Database.CreateExecutionStrategy();

            if (versionNumber == currentVersionNumber)
            {
                var promotion = await executionStrategy.ExecuteAsync(async () =>
                {
                    await using var transaction = await _db.Database.BeginTransactionAsync();
                    var replacementVersion = await _db.DocumentVersions
                        .Where(x => x.FileContentID == fileContentId)
                        .OrderByDescending(x => x.VersionNumber)
                        .FirstOrDefaultAsync();
                    if (replacementVersion == null)
                        throw new InvalidOperationException("No saved version is available to replace the current document.");

                    var previousStorageKey = record.StorageKey;
                    record.StorageKey = replacementVersion.StorageKey;
                    record.FilePath = replacementVersion.FilePath;
                    record.FileSize = replacementVersion.FileSize;
                    record.FilePageCount = replacementVersion.FilePageCount;
                    record.CurrentVersionNumber = replacementVersion.VersionNumber;
                    record.CurrentVersionCreatedBy = replacementVersion.CreatedBy;
                    record.CurrentVersionCreatedUtc = replacementVersion.CreatedUtc;
                    var promoted = replacementVersion.VersionNumber;

                    _db.DocumentVersions.Remove(replacementVersion);
                    await _db.SaveChangesAsync();
                    await transaction.CommitAsync();

                    return new { PreviousStorageKey = previousStorageKey, PromotedVersionNumber = promoted };
                });

                storageKeyToCleanup = promotion.PreviousStorageKey;
                promotedVersionNumber = promotion.PromotedVersionNumber;

                if (!string.IsNullOrWhiteSpace(storageKeyToCleanup) &&
                    !string.Equals(storageKeyToCleanup, record.StorageKey, StringComparison.Ordinal))
                {
                    var stillReferenced = await _db.DocumentVersions.AnyAsync(x =>
                        x.FileContentID == fileContentId && x.StorageKey == storageKeyToCleanup);
                    if (!stillReferenced)
                    {
                        try { await _storage.DeleteAsync(storageKeyToCleanup); }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Replaced current version blob cleanup failed for document {FileContentId}.", fileContentId);
                        }
                    }
                }

                _documentIndexQueue.Enqueue(fileContentId);
                await LogAuditEvent(userId.Value, record.DepartmentId, record.FileContentID,
                    "VersionDelete", "Document", "Document", record.FileTitle,
                    "Deleted current updated version " + versionNumber + " and promoted saved version " + promotedVersionNumber + ".");
                return Ok(new { Success = true, DeletedVersionNumber = versionNumber,
                    PromotedVersionNumber = promotedVersionNumber,
                    Message = "The current version was deleted and the newest remaining saved version is now current." });
            }

            storageKeyToCleanup = await executionStrategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _db.Database.BeginTransactionAsync();
                var version = await _db.DocumentVersions.FirstOrDefaultAsync(x =>
                    x.FileContentID == fileContentId && x.VersionNumber == versionNumber);
                if (version == null)
                    throw new KeyNotFoundException("That saved version was not found.");

                var key = version.StorageKey;
                _db.DocumentVersions.Remove(version);
                await _db.SaveChangesAsync();
                await transaction.CommitAsync();
                return key;
            });

            if (!string.IsNullOrWhiteSpace(storageKeyToCleanup))
            {
                var isCurrentBlob = string.Equals(record.StorageKey, storageKeyToCleanup, StringComparison.Ordinal);
                var isReferencedByHistory = await _db.DocumentVersions.AnyAsync(x =>
                    x.FileContentID == fileContentId && x.StorageKey == storageKeyToCleanup);
                if (!isCurrentBlob && !isReferencedByHistory)
                {
                    try { await _storage.DeleteAsync(storageKeyToCleanup); }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Deleted version blob cleanup failed for document {FileContentId}, version {VersionNumber}.", fileContentId, versionNumber);
                    }
                }
            }

            await LogAuditEvent(userId.Value, record.DepartmentId, record.FileContentID,
                "VersionDelete", "Document", "Document", record.FileTitle,
                "Deleted archived document version " + versionNumber + ".");
            return Ok(new { Success = true, DeletedVersionNumber = versionNumber,
                Message = "The saved document version was deleted." });
        }

        // Replaces the binary of an existing PDF only after the caller confirms in the UI.
        // A new blob key is written first so a failed upload or DB update never destroys the current document.
        [HttpPost]
        [Route("FileContent/ReplacePdf/{fileContentId:long}")]
        [RequestSizeLimit(104857600)]
        [RequestFormLimits(MultipartBodyLengthLimit = 104857600)]
        public async Task<IActionResult> ReplacePdf(long fileContentId, [FromForm] Microsoft.AspNetCore.Http.IFormFile file)
        {
            const long maxBytes = 100L * 1024L * 1024L;
            if (file == null || file.Length == 0)
                return BadRequest(new { message = "The edited PDF is empty." });
            if (file.Length > maxBytes)
                return StatusCode(413, new { message = "The edited PDF cannot exceed 100 MB." });

            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();
            if (!await CanAccessFile(userId.Value, fileContentId)) return Forbid();

            var record = await _db.FileContent.FirstOrDefaultAsync(x =>
                x.FileContentID == fileContentId && x.IsDeleted == 0);
            if (record == null) return NotFound(new { message = "Document not found." });
            if (!string.Equals(Path.GetExtension(record.FilePath), ".pdf", StringComparison.OrdinalIgnoreCase))
                return BadRequest(new { message = "Only PDF documents can be replaced through the PDF editor." });

            var enterpriseId = await _db.Department
                .Where(d => d.DepartmenId == record.DepartmentId && d.Isactive == true)
                .Select(d => (long?)d.EnterpriseId).FirstOrDefaultAsync();
            if (!enterpriseId.HasValue) return Forbid();
            var blocked = SubscriptionWriteBlocked(await GetActiveSubscription(enterpriseId.Value));
            if (blocked != null) return blocked;

            var archivedVersionCount = await _db.DocumentVersions.CountAsync(x => x.FileContentID == fileContentId);
            if (archivedVersionCount + 1 >= 5)
                return Conflict(new { code = "version_limit_reached", message = "This document already has 5 versions (the original copy plus 4 updates). Delete an older updated version from Version History before saving another edit. The original copy cannot be deleted." });

            // Validate the uploaded content before storing it. The size limit bounds memory use.
            byte[] pdfBytes;
            using (var buffer = new MemoryStream())
            {
                await file.CopyToAsync(buffer);
                pdfBytes = buffer.ToArray();
            }
            try
            {
                using (var validationStream = new MemoryStream(pdfBytes, false))
                using (var reader = new PdfReader(validationStream))
                using (var pdf = new PdfDocument(reader))
                {
                    if (pdf.GetNumberOfPages() < 1)
                        return BadRequest(new { message = "The uploaded PDF contains no pages." });
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Rejected invalid edited PDF for document {FileContentId}.", fileContentId);
                return BadRequest(new { message = "The edited file is not a valid readable PDF." });
            }

            var newStorageKey = "enterprise-" + enterpriseId.Value + "/department-" +
                record.DepartmentId + "/" + Guid.NewGuid().ToString("N") + ".pdf";
            List<string> cleanupKeys;
            try
            {
                using (var uploadStream = new MemoryStream(pdfBytes, false))
                    await _storage.UploadAsync(uploadStream, newStorageKey, "application/pdf");

                cleanupKeys = await ArchiveCurrentVersion(userId.Value, record, enterpriseId.Value);
                record.StorageKey = newStorageKey;
                record.FileContentData = null;
                record.FileSize = pdfBytes.LongLength.ToString();
                record.FilePageCount = null;
                record.CurrentVersionNumber = Math.Max(1, record.CurrentVersionNumber) + 1;
                record.CurrentVersionCreatedBy = await GetActorDisplayName(userId.Value);
                record.CurrentVersionCreatedUtc = DateTime.UtcNow;
                await _db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                try { await _storage.DeleteAsync(newStorageKey); } catch { /* retain original document */ }
                _logger.LogError(ex, "Failed to replace PDF document {FileContentId}.", fileContentId);
                return StatusCode(500, new { message = "The edited PDF could not be saved. The existing document was retained." });
            }

            await CleanupVersionBlobs(cleanupKeys);

            await LogAuditEvent(userId.Value, record.DepartmentId, record.FileContentID,
                "Edit", "Document", "Document", record.FileTitle,
                "PDF document edited and saved.");
            _documentIndexQueue.Enqueue(fileContentId);
            return Ok(new
            {
                Success = true,
                FileContentID = record.FileContentID,
                FileTitle = record.FileTitle,
                FileSize = record.FileSize,
                Message = "The existing PDF document was replaced successfully."
            });
        }

        // Replaces an existing Excel workbook after explicit confirmation in the client.
        // The new blob is written first; the current document remains available if validation or persistence fails.
        [HttpPost]
        [Route("FileContent/ReplaceExcel/{fileContentId:long}")]
        [RequestSizeLimit(104857600)]
        [RequestFormLimits(MultipartBodyLengthLimit = 104857600)]
        public async Task<IActionResult> ReplaceExcel(long fileContentId, [FromForm] Microsoft.AspNetCore.Http.IFormFile file)
        {
            const long maxBytes = 100L * 1024L * 1024L;
            if (file == null || file.Length == 0)
                return BadRequest(new { message = "The edited Excel workbook is empty." });
            if (file.Length > maxBytes)
                return StatusCode(413, new { message = "The edited workbook cannot exceed 100 MB." });

            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();
            if (!await CanAccessFile(userId.Value, fileContentId)) return Forbid();

            var record = await _db.FileContent.FirstOrDefaultAsync(x =>
                x.FileContentID == fileContentId && x.IsDeleted == 0);
            if (record == null) return NotFound(new { message = "Document not found." });

            var currentExtension = Path.GetExtension(record.FilePath);
            if (!string.Equals(currentExtension, ".xlsx", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(currentExtension, ".xls", StringComparison.OrdinalIgnoreCase))
                return BadRequest(new { message = "Only Excel documents can be replaced through the spreadsheet editor." });

            var enterpriseId = await _db.Department
                .Where(d => d.DepartmenId == record.DepartmentId && d.Isactive == true)
                .Select(d => (long?)d.EnterpriseId).FirstOrDefaultAsync();
            if (!enterpriseId.HasValue) return Forbid();
            var blocked = SubscriptionWriteBlocked(await GetActiveSubscription(enterpriseId.Value));
            if (blocked != null) return blocked;

            var archivedVersionCount = await _db.DocumentVersions.CountAsync(x => x.FileContentID == fileContentId);
            if (archivedVersionCount + 1 >= 5)
                return Conflict(new { code = "version_limit_reached", message = "This document already has 5 versions (the original copy plus 4 updates). Delete an older updated version from Version History before saving another edit. The original copy cannot be deleted." });

            byte[] workbookBytes;
            using (var buffer = new MemoryStream())
            {
                await file.CopyToAsync(buffer);
                workbookBytes = buffer.ToArray();
            }

            // XLSX is an OOXML ZIP package. Check its required workbook parts before replacing anything.
            try
            {
                using (var stream = new MemoryStream(workbookBytes, false))
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, false))
                {
                    if (archive.GetEntry("[Content_Types].xml") == null ||
                        archive.GetEntry("xl/workbook.xml") == null)
                        return BadRequest(new { message = "The uploaded file is not a valid XLSX workbook." });
                }
            }
            catch (InvalidDataException ex)
            {
                _logger.LogWarning(ex, "Rejected invalid XLSX upload for document {FileContentId}.", fileContentId);
                return BadRequest(new { message = "The uploaded file is not a valid readable XLSX workbook." });
            }

            var newStorageKey = "enterprise-" + enterpriseId.Value + "/department-" +
                record.DepartmentId + "/" + Guid.NewGuid().ToString("N") + ".xlsx";
            var oldFilePath = record.FilePath;
            var oldStorageKey = record.StorageKey;
            List<string> cleanupKeys;
            try
            {
                using (var uploadStream = new MemoryStream(workbookBytes, false))
                    await _storage.UploadAsync(uploadStream, newStorageKey,
                        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");

                cleanupKeys = await ArchiveCurrentVersion(userId.Value, record, enterpriseId.Value);
                record.StorageKey = newStorageKey;
                record.FilePath = Path.ChangeExtension(record.FilePath, ".xlsx");
                record.FileContentData = null;
                record.FileSize = workbookBytes.LongLength.ToString();
                record.FilePageCount = null;
                record.CurrentVersionNumber = Math.Max(1, record.CurrentVersionNumber) + 1;
                await _db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                record.FilePath = oldFilePath;
                record.StorageKey = oldStorageKey;
                try { await _storage.DeleteAsync(newStorageKey); } catch { /* retain original document */ }
                _logger.LogError(ex, "Failed to replace Excel document {FileContentId}.", fileContentId);
                return StatusCode(500, new { message = "The edited workbook could not be saved. The existing document was retained." });
            }

            await CleanupVersionBlobs(cleanupKeys);

            await LogAuditEvent(userId.Value, record.DepartmentId, record.FileContentID,
                "Edit", "Document", "Document", record.FileTitle,
                "Excel document edited and saved.");
            _documentIndexQueue.Enqueue(fileContentId);
            return Ok(new
            {
                Success = true,
                FileContentID = record.FileContentID,
                FileTitle = record.FileTitle,
                FileSize = record.FileSize,
                Message = "The existing Excel document was replaced successfully."
            });
        }

        [HttpGet]
        [Route("FileContent/CanMove/{enterpriseId:long}")]
        public async Task<IActionResult> CanMove(long enterpriseId)
        {
            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();

            var account = await _db.loginAccount.AsNoTracking()
                .FirstOrDefaultAsync(x => x.LoginAccountID == userId.Value && x.IsActive == true);
            if (account == null || account.IsSuperAdmin == true || account.IsSpecialUser == true)
                return Ok(new { canMove = false });

            var linked = await _db.LoginAccountEnterPrise.AnyAsync(x =>
                x.LoginAccountID == userId.Value && x.EnterPriseID == enterpriseId && x.IsActive == true);
            if (!linked) return Ok(new { canMove = false });

            var ownerEmail = await _db.CustomerSubscriptions.AsNoTracking()
                .Where(x => x.EnterpriseId == enterpriseId &&
                    (x.Status == "Active" || x.Status == "GracePeriod" || x.Status == "Expired"))
                .OrderByDescending(x => x.PeriodEndUtc)
                .ThenByDescending(x => x.Id)
                .Select(x => x.Email)
                .FirstOrDefaultAsync();
            var accountEmail = (account.EmailAddress ?? account.Username ?? string.Empty).Trim();
            var canMove = !string.IsNullOrWhiteSpace(ownerEmail) &&
                (string.Equals(ownerEmail.Trim(), accountEmail, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(ownerEmail.Trim(), (account.Username ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase));

            return Ok(new { canMove });
        }

        [HttpPost]
        [Route("FileContent/Move")]
        public async Task<IActionResult> Move([FromBody] MoveFilesRequest model)
        {
            if (model?.FileContentIds == null || !model.FileContentIds.Any() || model.TargetDepartmentId <= 0)
                return BadRequest(new { message = "Select at least one document and a destination department." });

            var fileIds = model.FileContentIds.Where(id => id > 0).Distinct().ToList();
            if (fileIds.Count == 0 || fileIds.Count > 200)
                return BadRequest(new { message = "Select between 1 and 200 valid documents." });

            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();

            var account = await _db.loginAccount.AsNoTracking()
                .FirstOrDefaultAsync(x => x.LoginAccountID == userId.Value && x.IsActive == true);
            if (account == null || account.IsSuperAdmin == true || account.IsSpecialUser == true)
                return Forbid();

            var target = await (from department in _db.Department
                                join enterprise in _db.EnterPrise on department.EnterpriseId equals enterprise.EnterPriseID
                                where department.DepartmenId == model.TargetDepartmentId
                                      && department.Isactive == true && enterprise.IsActive == 1
                                select new { department.DepartmenId, department.EnterpriseId, department.DepartmentName })
                               .FirstOrDefaultAsync();
            if (target == null) return BadRequest(new { message = "The destination department is unavailable." });

            var enterpriseLinkExists = await _db.LoginAccountEnterPrise.AnyAsync(x =>
                x.LoginAccountID == userId.Value && x.EnterPriseID == target.EnterpriseId && x.IsActive == true);
            if (!enterpriseLinkExists) return Forbid();

            // Only the primary subscriber (the email on the enterprise subscription)
            // may move documents across departments. Team membership alone is not enough.
            var ownerEmail = await _db.CustomerSubscriptions.AsNoTracking()
                .Where(x => x.EnterpriseId == target.EnterpriseId &&
                    (x.Status == "Active" || x.Status == "GracePeriod" || x.Status == "Expired"))
                .OrderByDescending(x => x.PeriodEndUtc)
                .ThenByDescending(x => x.Id)
                .Select(x => x.Email)
                .FirstOrDefaultAsync();
            var accountEmail = (account.EmailAddress ?? account.Username ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(ownerEmail) ||
                !(string.Equals(ownerEmail.Trim(), accountEmail, StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(ownerEmail.Trim(), (account.Username ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)))
                return StatusCode(403, new { message = "Only the primary enterprise subscriber can move documents between departments." });

            var writeBlocked = SubscriptionWriteBlocked(await GetActiveSubscription(target.EnterpriseId));
            if (writeBlocked != null) return writeBlocked;

            var files = await _db.FileContent
                .Where(x => fileIds.Contains(x.FileContentID) && x.IsDeleted == 0)
                .ToListAsync();
            if (files.Count != fileIds.Count)
                return NotFound(new { message = "One or more selected documents could not be found." });

            var sourceDepartmentIds = files.Where(x => x.DepartmentId.HasValue)
                .Select(x => x.DepartmentId.Value).Distinct().ToList();
            var sourceDepartments = await _db.Department.AsNoTracking()
                .Where(x => sourceDepartmentIds.Contains(x.DepartmenId) && x.Isactive == true)
                .Select(x => new { x.DepartmenId, x.EnterpriseId, x.DepartmentName })
                .ToListAsync();

            if (sourceDepartments.Count != sourceDepartmentIds.Count ||
                sourceDepartments.Any(x => x.EnterpriseId != target.EnterpriseId) ||
                files.Any(x => !x.DepartmentId.HasValue))
                return BadRequest(new { message = "Documents can only be moved between active departments in the same enterprise." });

            if (files.All(x => x.DepartmentId == target.DepartmenId))
                return Ok(new { success = true, movedCount = 0, message = "All selected documents are already in that department." });

            var originalDepartmentByFileId = files.ToDictionary(
                x => x.FileContentID, x => x.DepartmentId.Value);

            var strategy = _db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                using (var transaction = await _db.Database.BeginTransactionAsync())
                {
                    foreach (var file in files)
                    {
                        file.DepartmentId = target.DepartmenId;
                    }

                    // Keep the searchable text index aligned with the new department;
                    // the file binary, ID, notes, annotations and storage key remain unchanged.
                    var indexes = await _db.DocumentContentIndex
                        .Where(x => fileIds.Contains(x.FileContentID))
                        .ToListAsync();
                    foreach (var index in indexes)
                        index.DepartmentId = target.DepartmenId;

                    await _db.SaveChangesAsync();
                    await transaction.CommitAsync();
                }
            });

            var sourceDepartmentNames = sourceDepartments.ToDictionary(
                x => x.DepartmenId, x => x.DepartmentName);
            foreach (var item in files)
            {
                var sourceDepartmentId = originalDepartmentByFileId[item.FileContentID];
                var sourceName = sourceDepartmentNames.TryGetValue(
                    sourceDepartmentId, out var originalName)
                    ? originalName : "another department";

                await LogAuditEvent(userId.Value, target.DepartmenId, item.FileContentID,
                    "Move", "Document", "Document", item.FileTitle,
                    "Document moved from " + sourceName + " to " + target.DepartmentName + ".");
            }

            return Ok(new
            {
                success = true,
                movedCount = files.Count,
                targetDepartmentId = target.DepartmenId,
                targetDepartmentName = target.DepartmentName,
                message = files.Count + " document(s) moved successfully."
            });
        }

        [HttpDelete]
        [Route("FileContent/Delete")]
        public async Task<IActionResult> Delete([FromBody] DeleteFilesRequest model)
        {
            if (model?.FileContentIds == null || !model.FileContentIds.Any())
                return BadRequest("Please provide at least one FileContentID.");

            var userId = await GetCurrentLoginAccountId();
            if (userId == null) return Unauthorized();

            // Fail the entire request if even one file is outside the user's access.
            foreach (var fileId in model.FileContentIds.Distinct())
            {
                if (!await CanAccessFile(userId.Value, fileId))
                    return Forbid();

                var enterpriseId = await (from f in _db.FileContent
                                          join d in _db.Department on f.DepartmentId equals d.DepartmenId
                                          where f.FileContentID == fileId && f.IsDeleted == 0
                                          select (long?)d.EnterpriseId).FirstOrDefaultAsync();
                if (!enterpriseId.HasValue) return NotFound();
                var writeBlocked = SubscriptionWriteBlocked(await GetActiveSubscription(enterpriseId.Value));
                if (writeBlocked != null) return writeBlocked;
            }

            var auditFiles = await _db.FileContent.AsNoTracking()
                .Where(x => model.FileContentIds.Distinct().Contains(x.FileContentID))
                .Select(x => new { x.FileContentID, x.DepartmentId, x.FileTitle }).ToListAsync();

            var result = await _fileService.DeleteFiles(model.FileContentIds);
            if (!result) return NotFound("No files found to delete.");

            foreach (var item in auditFiles)
                await LogAuditEvent(userId.Value, item.DepartmentId, item.FileContentID,
                    "Delete", "Document", "Document", item.FileTitle, "Document deleted.");

            return Ok(new
            {
                Success = true,
                Message = "Files deleted successfully.",
                DeletedIds = model.FileContentIds
            });
        }
    }
}
