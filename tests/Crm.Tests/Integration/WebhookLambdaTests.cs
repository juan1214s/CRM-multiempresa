using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Amazon;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.Lambda.SQSEvents;
using Crm.Application;
using Crm.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Crm.Tests;

[Collection(IntegrationCollection.Name)]
public class WebhookLambdaTests(CrmApiFactory factory)
{
    private const string QueueUrl = "https://sqs.us-east-1.amazonaws.com/000000000000/test-queue";

    [Fact]
    public async Task WebhookClaimAndDeliverLambdas_FlowEndToEndThroughSqs()
    {
        var sqs = new CapturingSqsClient();
        var sender = new RecordingWebhookSender();
        await using var services = BuildLambdaServices(sqs, sender);
        var (admin, deliveryId) = await SeedPendingDeliveryAsync();

        var processed = await new Crm.Lambda.WebhookClaim.Function(services).FunctionHandler();

        Assert.True(processed >= 1);
        var queued = Assert.Single(sqs.Messages, m => m.Body == deliveryId.ToString());

        var sqsEvent = new SQSEvent
        {
            Records = [new SQSEvent.SQSMessage { MessageId = queued.MessageId, Body = queued.Body }]
        };
        var response = await new Crm.Lambda.WebhookDeliver.Function(services).FunctionHandler(sqsEvent);

        Assert.Empty(response.BatchItemFailures);
        Assert.Contains(sender.Requests, r => r.DeliveryId == deliveryId && r.EventType == "customer.created");

        var delivery = Assert.Single(await DeliveriesAsync(admin), d => d.Id == deliveryId);
        Assert.Equal("delivered", delivery.Status);
        Assert.Equal(200, delivery.ResponseCode);
    }

    [Fact]
    public async Task WebhookDeliverLambda_DeliversValidMessageAndReportsOnlyInvalidMessageInBatch()
    {
        var sqs = new CapturingSqsClient();
        var sender = new RecordingWebhookSender();
        await using var services = BuildLambdaServices(sqs, sender);
        var (admin, deliveryId) = await SeedPendingDeliveryAsync();

        var sqsEvent = new SQSEvent
        {
            Records =
            [
                new SQSEvent.SQSMessage { MessageId = "msg-valid", Body = deliveryId.ToString() },
                new SQSEvent.SQSMessage { MessageId = "msg-invalid", Body = "no-es-un-id" }
            ]
        };

        var response = await new Crm.Lambda.WebhookDeliver.Function(services).FunctionHandler(sqsEvent);

        var failure = Assert.Single(response.BatchItemFailures);
        Assert.Equal("msg-invalid", failure.ItemIdentifier);
        Assert.Contains(sender.Requests, r => r.DeliveryId == deliveryId && r.EventType == "customer.created");

        var delivery = Assert.Single(await DeliveriesAsync(admin), d => d.Id == deliveryId);
        Assert.Equal("delivered", delivery.Status);
        Assert.Equal(200, delivery.ResponseCode);
    }

    private ServiceProvider BuildLambdaServices(IAmazonSQS sqs, IWebhookSender sender) =>
        WorkerHost.BuildServiceProvider(
            config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Crm"] = factory.ConnectionString,
                ["Webhooks:BatchSize"] = "1000",
                ["Webhooks:SqsQueueUrl"] = QueueUrl
            }),
            (services, _) =>
            {
                services.AddSingleton(sqs);
                services.AddSingleton(sender);
            });

    private async Task<(HttpClient Admin, long DeliveryId)> SeedPendingDeliveryAsync()
    {
        var (admin, _) = await factory.NewAdminSessionAsync("Lambda webhook test");
        var subResponse = await admin.PostAsJsonAsync(
            "/api/webhooks/subscriptions",
            new CreateSubscriptionRequest("https://tienda.ejemplo.com/hooks", ["customer.created"]));
        Assert.Equal(HttpStatusCode.Created, subResponse.StatusCode);

        var customerResponse = await admin.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(TestApi.UniqueEmail()));
        Assert.Equal(HttpStatusCode.Created, customerResponse.StatusCode);

        var delivery = Assert.Single(await DeliveriesAsync(admin));
        Assert.Equal("pending", delivery.Status);
        return (admin, delivery.Id);
    }

    private static async Task<List<DeliveryResponse>> DeliveriesAsync(HttpClient admin) =>
        (await admin.GetFromJsonAsync<List<DeliveryResponse>>("/api/webhooks/deliveries"))!;

    private sealed class CapturingSqsClient() : AmazonSQSClient(new AnonymousAWSCredentials(), RegionEndpoint.USEast1)
    {
        public ConcurrentQueue<(string MessageId, string Body)> Messages { get; } = new();

        public override Task<SendMessageBatchResponse> SendMessageBatchAsync(
            SendMessageBatchRequest request,
            CancellationToken cancellationToken = default)
        {
            var response = new SendMessageBatchResponse { Successful = [], Failed = [] };
            foreach (var entry in request.Entries)
            {
                var messageId = $"msg-{entry.Id}";
                Messages.Enqueue((messageId, entry.MessageBody));
                response.Successful.Add(new SendMessageBatchResultEntry { Id = entry.Id, MessageId = messageId });
            }
            return Task.FromResult(response);
        }
    }

    private sealed class RecordingWebhookSender : IWebhookSender
    {
        public ConcurrentBag<WebhookRequest> Requests { get; } = [];

        public Task<WebhookSendResult> SendAsync(WebhookRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(new WebhookSendResult(true, 200, "ok"));
        }
    }
}
