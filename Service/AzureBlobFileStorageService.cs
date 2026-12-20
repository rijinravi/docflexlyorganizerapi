using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Service
{
    public interface IFileStorageService
    {
        Task<string> UploadAsync(Stream content, string storageKey, string contentType);
        Task<Stream> OpenReadAsync(string storageKey);
        Task DeleteAsync(string storageKey);
        Task<bool> CheckAvailabilityAsync();
    }

    /// <summary>
    /// Private Azure Blob Storage adapter. Container creation is performed asynchronously
    /// and failures are logged with the full exception on the API server.
    /// </summary>
    public sealed class AzureBlobFileStorageService : IFileStorageService
    {
        private readonly IConfiguration _configuration;
        private readonly ILogger<AzureBlobFileStorageService> _logger;
        private readonly SemaphoreSlim _initializationLock = new SemaphoreSlim(1, 1);
        private BlobContainerClient _container;

        public AzureBlobFileStorageService(
            IConfiguration configuration,
            ILogger<AzureBlobFileStorageService> logger)
        {
            _configuration = configuration;
            _logger = logger;
        }

        private async Task<BlobContainerClient> GetContainerAsync()
        {
            if (_container != null)
                return _container;

            await _initializationLock.WaitAsync();
            try
            {
                if (_container != null)
                    return _container;

                var connectionString = _configuration["AzureBlobStorage:ConnectionString"];
                var containerName = _configuration["AzureBlobStorage:ContainerName"];

                if (string.IsNullOrWhiteSpace(connectionString))
                    throw new InvalidOperationException(
                        "Azure Blob Storage connection string is missing. Configure AzureBlobStorage:ConnectionString.");

                if (string.IsNullOrWhiteSpace(containerName))
                    throw new InvalidOperationException(
                        "Azure Blob Storage container name is missing. Configure AzureBlobStorage:ContainerName.");

                var service = new BlobServiceClient(connectionString);
                var container = service.GetBlobContainerClient(containerName);

                // The container must remain private; API authorization controls access.
                await container.CreateIfNotExistsAsync(PublicAccessType.None);
                _container = container;

                _logger.LogInformation(
                    "Azure Blob Storage initialized. Account={AccountName}; Container={ContainerName}",
                    service.AccountName, containerName);

                return _container;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to initialize Azure Blob Storage container.");
                throw;
            }
            finally
            {
                _initializationLock.Release();
            }
        }

        public async Task<bool> CheckAvailabilityAsync()
        {
            try
            {
                var connectionString = _configuration["AzureBlobStorage:ConnectionString"];
                var containerName = _configuration["AzureBlobStorage:ContainerName"];
                if (string.IsNullOrWhiteSpace(connectionString) || string.IsNullOrWhiteSpace(containerName))
                    return false;
                var service = new BlobServiceClient(connectionString);
                var container = service.GetBlobContainerClient(containerName);
                return await container.ExistsAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Azure Blob Storage availability check failed.");
                return false;
            }
        }

        public async Task<string> UploadAsync(Stream content, string storageKey, string contentType)
        {
            if (content == null) throw new ArgumentNullException(nameof(content));
            if (string.IsNullOrWhiteSpace(storageKey))
                throw new ArgumentException("Storage key is required.", nameof(storageKey));

            try
            {
                var container = await GetContainerAsync();
                var blob = container.GetBlobClient(storageKey);
                await blob.UploadAsync(content, new BlobUploadOptions
                {
                    HttpHeaders = new BlobHttpHeaders
                    {
                        ContentType = string.IsNullOrWhiteSpace(contentType)
                            ? "application/octet-stream" : contentType
                    }
                });

                _logger.LogInformation("Azure Blob upload completed. BlobName={BlobName}", storageKey);
                return storageKey;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Azure Blob upload failed. BlobName={BlobName}", storageKey);
                throw;
            }
        }

        public async Task<Stream> OpenReadAsync(string storageKey)
        {
            if (string.IsNullOrWhiteSpace(storageKey))
                throw new ArgumentException("Storage key is required.", nameof(storageKey));

            try
            {
                var container = await GetContainerAsync();
                var blob = container.GetBlobClient(storageKey);
                if (!await blob.ExistsAsync())
                    throw new FileNotFoundException("Document was not found in Azure Blob Storage.");

                return await blob.OpenReadAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Azure Blob download/open failed. BlobName={BlobName}", storageKey);
                throw;
            }
        }

        public async Task DeleteAsync(string storageKey)
        {
            if (string.IsNullOrWhiteSpace(storageKey)) return;

            try
            {
                var container = await GetContainerAsync();
                await container.GetBlobClient(storageKey)
                    .DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Azure Blob delete failed. BlobName={BlobName}", storageKey);
                throw;
            }
        }
    }
}
