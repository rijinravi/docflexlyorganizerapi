# DocFlexly extracted-content indexing

## What changed
- PDF uploads are text-extracted once per page and stored in dbo.DocumentContentIndex.
- XLSX uploads are text-extracted once per worksheet and stored in the same index.
- Content search queries the extracted-text index and no longer loads FileContent binary rows or opens every PDF/Excel file on each search.
- Search remains restricted by the caller's accessible department IDs in FileContentController.
- Reindex endpoint: POST `FileContent/ReindexContent/{fileContentId}`. It checks the caller's access to the document.
- Soft-deleting files also removes their index rows.
- Original file bytes remain in dbo.FileContent. This change does not migrate binary storage to MinIO/S3.

## Deployment
1. Back up the database.
2. Run `Database/DocumentContentIndex.sql` against the API database.
3. Deploy the updated API.
4. New PDF and XLSX uploads are indexed automatically after the original FileContent row is saved.
5. Reindex existing documents using the authenticated `FileContent/ReindexContent/{fileContentId}` endpoint.

## Important limitations
- The index stores one row per PDF page and one row per Excel worksheet.
- Current content search uses SQL substring matching (`Contains`) over extracted text. This avoids repeatedly loading document binaries, but is not yet SQL Server Full-Text Search. For very large indexes, add SQL Server Full-Text Search or OpenSearch after measuring real workload.
- XLSX is supported by the current ClosedXML extraction path. Legacy `.xls` files are not indexed by this implementation.
- Image-only/scanned PDFs have no extractable text and need OCR; this change does not add OCR.
- Existing documents need reindexing. Until then, content searches will not find them through the new index.
- If extraction fails during upload, the original upload still succeeds; retry indexing with the reindex endpoint.
- The API currently targets .NET Core 3.1. This change intentionally keeps the existing target framework and package versions.
