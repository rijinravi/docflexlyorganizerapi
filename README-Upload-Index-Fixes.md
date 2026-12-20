# DocFlexly upload, date-filter and content-index fixes

## Changes
1. Angular relative date filters now send local wall-clock timestamps instead of `toISOString()` UTC timestamps. The SQL `CreatedDate` values in this application are written with `DateTime.Now`, so converting browser local time to UTC caused recent records to be filtered out (e.g. India time was shifted back 5 hours 30 minutes).
2. Custom date ranges now include the full selected end date.
3. API upload response includes `ContentIndexingSucceeded` and `ContentIndexingMessage` (non-persisted fields on `FileContent`) so Angular can distinguish a successful upload from a successful content index.
4. Index extraction logs exception details and supports PDF, XLSX and CSV. Scanned PDFs and unsupported `.xls` files report that no searchable text was indexed; OCR and legacy XLS extraction are not added here.
5. Existing index rows are replaced only after extraction succeeds, preventing a failed reindex from deleting a previously valid index.
6. Content search requires an explicit department scope to avoid cross-department results.
7. Added SQL diagnostics script.

## Deployment
1. Back up the database and current source.
2. Run `Database/DocumentContentIndex.sql` against the exact database used by the API. Confirm the API connection string points to that database.
3. Deploy the API.
4. Deploy the updated Angular `src` files.
5. Upload one searchable PDF and one XLSX; inspect the upload response for `ContentIndexingSucceeded: true`.
6. Run `Database/DocumentContentIndex-Diagnostics.sql` to verify index rows and active document counts.
7. Reindex existing documents using the authenticated endpoint `POST /FileContent/ReindexContent/{fileContentId}`.

## Notes
- The document upload remains successful when extraction fails; the response now reports the indexing failure instead of silently implying it was indexed.
- `.xls` is accepted by the existing UI but is not indexed by this version. Use `.xlsx` or convert legacy `.xls` to `.xlsx`.
- Image-only PDFs require OCR and will not produce index rows until OCR is implemented.
- Build and runtime tests must be run in the customer's Visual Studio/.NET environment; they were not run while preparing this package.
