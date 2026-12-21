using Amazon;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Crm.Infrastructure;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;

namespace Crm.Tests;

public class SqsWebhookQueueTests
{
    private const string QueueUrl = "https://sqs.us-east-1.amazonaws.com/000000000000/webhook-deliveries";

    [Fact]
    public async Task EnqueueAsync_EmptyList_DoesNotCallSqs()
    {
        var sqs = new FakeSqsClient();
        var queue = CreateQueue(sqs, QueueUrl);

        await queue.EnqueueAsync([]);

        Assert.Empty(sqs.Batches);
    }

    [Fact]
    public async Task EnqueueAsync_MissingQueueUrl_ThrowsInvalidOperationException()
    {
        var sqs = new FakeSqsClient();
        var queue = CreateQueue(sqs, "");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => queue.EnqueueAsync([1, 2]));
        Assert.Contains("SqsQueueUrl", ex.Message);
        Assert.Empty(sqs.Batches);
    }

    [Fact]
    public async Task EnqueueAsync_SplitsMoreThanTenIdsIntoBatchesOfTen()
    {
        var sqs = new FakeSqsClient();
        var queue = CreateQueue(sqs, QueueUrl);
        var ids = Enumerable.Range(1, 12).Select(i => (long)i).ToList();

        await queue.EnqueueAsync(ids);

        Assert.Equal(2, sqs.Batches.Count);
        Assert.Equal(10, sqs.Batches[0].Entries.Count);
        Assert.Equal(2, sqs.Batches[1].Entries.Count);
        Assert.All(sqs.Batches, b => Assert.Equal(QueueUrl, b.QueueUrl));
        Assert.Equal(
            ids.Select(i => i.ToString()),
            sqs.Batches.SelectMany(b => b.Entries).Select(e => e.MessageBody));
        Assert.Equal(
            ids.Select(i => i.ToString()),
            sqs.Batches.SelectMany(b => b.Entries).Select(e => e.Id));
    }

    [Fact]
    public async Task EnqueueAsync_PartialBatchFailure_LogsErrorAndContinuesRemainingBatches()
    {
        var sqs = new FakeSqsClient
        {
            FailIds = new HashSet<string> { "3" }
        };
        var logger = new FakeLogger<SqsWebhookQueue>();
        var queue = CreateQueue(sqs, QueueUrl, logger);
        var ids = Enumerable.Range(1, 12).Select(i => (long)i).ToList();

        await queue.EnqueueAsync(ids);

        Assert.Equal(2, sqs.Batches.Count);
        var error = Assert.Single(logger.Collector.GetSnapshot(), r => r.Level == LogLevel.Error);
        Assert.Contains("3", error.Message);
    }

    private static SqsWebhookQueue CreateQueue(
        IAmazonSQS sqs,
        string? queueUrl,
        ILogger<SqsWebhookQueue>? logger = null) =>
        new(sqs, Options.Create(new WebhookOptions { SqsQueueUrl = queueUrl }), logger ?? new FakeLogger<SqsWebhookQueue>());

    private sealed class FakeSqsClient() : AmazonSQSClient(new AnonymousAWSCredentials(), RegionEndpoint.USEast1)
    {
        public List<SendMessageBatchRequest> Batches { get; } = [];
        public HashSet<string> FailIds { get; init; } = [];

        public override Task<SendMessageBatchResponse> SendMessageBatchAsync(
            SendMessageBatchRequest request,
            CancellationToken cancellationToken = default)
        {
            Batches.Add(request);
            var response = new SendMessageBatchResponse { Successful = [], Failed = [] };
            foreach (var entry in request.Entries)
            {
                if (FailIds.Contains(entry.Id))
                {
                    response.Failed.Add(new BatchResultErrorEntry
                    {
                        Id = entry.Id,
                        Code = "InternalError",
                        Message = "simulated failure"
                    });
                }
                else
                {
                    response.Successful.Add(new SendMessageBatchResultEntry { Id = entry.Id, MessageId = $"msg-{entry.Id}" });
                }
            }
            return Task.FromResult(response);
        }
    }
}
