# DocFlexly Azure Blob local testing

## Important security action
The uploaded source archive contained live-looking SQL, JWT, SMTP and Azure Storage credentials.
They have been replaced with placeholders in this package. Rotate those credentials before
using the application again, especially the Azure Storage account key, SQL password, SMTP
password, JWT signing secret and JWT decryption key. Do not commit real secrets.

## Local configuration
Set these environment variables in the terminal used to launch the API (PowerShell example):

```powershell
$env:ConnectionStrings__ConnStr = "<your SQL connection string>"
$env:JWT__Secret = "<your JWT signing secret>"
$env:JWT__DecryptKey = "<your JWT decryption key>"
$env:AzureBlobStorage__ConnectionString = "<connection string for DocFlexlystorage2026>"
$env:AzureBlobStorage__ContainerName = "DocFlexly-documents"
$env:Email__Password = "<SMTP password>"
$env:Razorpay__KeySecret = "<Razorpay key secret>"
$env:Razorpay__WebhookSecret = "<Razorpay webhook secret>"
dotnet run
```

Alternatively use .NET User Secrets for local development. Do not put storage keys in Angular.

## What changed
- Azure container initialization is now asynchronous and thread-safe.
- Azure storage failures are logged through ASP.NET Core ILogger, including the exception and
  Azure response details, rather than relying only on Trace output.
- The upload controller logs the Blob upload exception and rethrows no secret details to the
  browser.
- The upload still writes the file bytes to Azure Blob Storage and writes only metadata plus
  StorageKey to SQL. FileContentData is explicitly null for new uploads.
- The container remains private; no anonymous blob access is enabled.

## Verify after running locally
1. Start the API with the environment variables above.
2. Upload a small PDF.
3. Check API logs/Visual Studio Output for `Azure Blob Storage initialized` and
   `Azure Blob upload completed`.
4. Confirm the blob appears under `DocFlexly-documents`.
5. Confirm SQL has a row with non-null StorageKey and FileContent (mapped from
   FileContentData) is NULL:

```sql
SELECT TOP 10
    FileContentID, FileTitle, FileSize, StorageKey,
    CASE WHEN FileContent IS NULL THEN 'NULL' ELSE 'NOT NULL' END AS SqlBinaryStatus
FROM dbo.FileContent
ORDER BY FileContentID DESC;
```

If the request still fails, the API log now contains the underlying exception. Common Azure
responses include 403 (authorization/network/firewall), 404 (container/name), or a connection
failure. Share the exception type, message and Azure status code only; never share keys,
connection strings, JWTs or passwords.

## Build status
This package was source-reviewed, but it has not been compiled or run here because the .NET SDK
and Angular CLI workspace dependencies are not available in this execution environment.
