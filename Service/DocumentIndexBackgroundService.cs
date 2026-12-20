using EnterpriseContentOrganizerAPI.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace EnterpriseContentOrganizerAPI.Service
{
    /// <summary>
    /// In-process queue containing document IDs only. Large document byte arrays
    /// are never copied into the queue or returned to the browser.
    /// </summary>
    public interface IDocumentIndexQueue
    {
        void Enqueue(long fileContentId);
        Task<long> DequeueAsync(CancellationToken cancellationToken);
    }

    public sealed class DocumentIndexQueue : IDocumentIndexQueue
    {
        private readonly ConcurrentQueue<long> _items = new ConcurrentQueue<long>();
        private readonly SemaphoreSlim _signal = new SemaphoreSlim(0);

        public void Enqueue(long fileContentId)
        {
            _items.Enqueue(fileContentId);
            _signal.Release();
        }

        public async Task<long> DequeueAsync(CancellationToken cancellationToken)
        {
            await _signal.WaitAsync(cancellationToken);
            long id;
            if (_items.TryDequeue(out id)) return id;
            return 0;
        }
    }

    public sealed class DocumentIndexBackgroundService : BackgroundService
    {
        private readonly IDocumentIndexQueue _queue;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<DocumentIndexBackgroundService> _logger;

        public DocumentIndexBackgroundService(
            IDocumentIndexQueue queue,
            IServiceScopeFactory scopeFactory,
            ILogger<DocumentIndexBackgroundService> logger)
        {
            _queue = queue;
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                long fileContentId;
                try
                {
                    fileContentId = await _queue.DequeueAsync(stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (fileContentId <= 0) continue;

                try
                {
                    using (var scope = _scopeFactory.CreateScope())
                    {
                        var fileService = scope.ServiceProvider.GetRequiredService<IFileService>();
                        var indexed = await fileService.ReindexFileContent(fileContentId);
                        if (!indexed)
                            _logger.LogWarning("Document {FileContentId} uploaded, but background indexing found no searchable text or failed.", fileContentId);
                        else
                            _logger.LogInformation("Background indexing completed for document {FileContentId}.", fileContentId);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Background indexing failed for document {FileContentId}.", fileContentId);
                }
            }
        }
    }
}
