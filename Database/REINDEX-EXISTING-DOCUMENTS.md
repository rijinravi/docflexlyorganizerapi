# Reindex existing documents

The new index is populated automatically for new PDF and XLSX uploads. Existing rows in `FileContent` are not backfilled by the SQL script because text extraction must be performed by the API using the configured PDF/Excel libraries.

For each existing document, call the authenticated endpoint:

`POST /FileContent/ReindexContent/{fileContentId}`

The caller must have access to the document's department. A successful response indicates that extractable text was indexed. A false response can mean the PDF is scanned/image-only, the file type is unsupported, or no text was extracted.

For a large existing repository, run this in controlled batches with a service account that has the required department access. Do not run an unbounded parallel batch; extraction consumes CPU and memory.
