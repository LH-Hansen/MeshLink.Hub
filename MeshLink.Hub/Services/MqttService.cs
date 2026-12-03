using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;
using System.Threading.Channels;

namespace MeshLink.Hub.Services;

public class MqttService(
    IConfiguration config,
    ILogger<MqttService> logger,
    PairingService pairingService,
    DeviceService deviceService,
    CommandService commandService,
    ConfigurationService configurationService) : BackgroundService
{
    private readonly IMqttClient _client =
        new MqttClientFactory().CreateMqttClient();

    private readonly Channel<(string Topic, string Payload)> _messages =
        Channel.CreateUnbounded<(string, string)>();

    public bool IsConnected => _client.IsConnected;

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(
                config["Mqtt:Host"],
                config.GetValue<int>("Mqtt:Port"))
            .WithCredentials(
                config["Mqtt:Username"],
                config["Mqtt:Password"])
            .WithClientId(config["Mqtt:ClientId"])
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .WithCleanSession()
            .Build();

        _client.ApplicationMessageReceivedAsync += e =>
        {
            var topic = e.ApplicationMessage.Topic;
            var payload = e.ApplicationMessage.ConvertPayloadToString();

            logger.LogInformation(
                "Received [{Topic}]: {Payload}", topic, payload);

            if (topic.StartsWith("meshlink/v1/pairing/") || topic.StartsWith("meshlink/v1/devices/"))
            {
                _messages.Writer.TryWrite((topic, payload));
            }

            return Task.CompletedTask;
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!_client.IsConnected)
                {
                    await _client.ConnectAsync(
                        options, stoppingToken);

                    await _client.SubscribeAsync(
                        new MqttClientSubscribeOptionsBuilder()
                            .WithTopicFilter(f => f
                                .WithTopic("meshlink/v1/#")
                                .WithQualityOfServiceLevel(
                                    MqttQualityOfServiceLevel.AtLeastOnce))
                            .Build(),
                        stoppingToken);

                    logger.LogInformation("MQTT connected");
                }

                while (_messages.Reader.TryRead(out var message))
                {
                    try
                    {
                        if (message.Topic.StartsWith("meshlink/v1/pairing/"))
                        {
                            var response = await pairingService.HandleAsync(
                                message.Topic,
                                message.Payload);

                            if (response.HasValue)
                            {
                                await PublishAsync(
                                    response.Value.Topic,
                                    response.Value.Payload);
                            }
                        }
                        else if (message.Topic.StartsWith("meshlink/v1/devices/"))
                        {
                            if (message.Topic.EndsWith("/config_ack"))
                            {
                                await configurationService.HandleAcknowledgmentAsync(
                                    message.Topic,
                                    message.Payload);
                            }
                            else if (message.Topic.EndsWith("/ack"))
                            {
                                commandService.HandleAcknowledgment(
                                    message.Topic,
                                    message.Payload);
                            }
                            else
                            {
                                await deviceService.HandleAsync(
                                    message.Topic,
                                    message.Payload);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Message processing failed");
                    }
                }
            }
            catch (Exception ex)
                when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "MQTT connection failed");

                await Task.Delay(5000, stoppingToken);
            }

            await Task.Delay(250, stoppingToken);
        }
    }

    public async Task PublishAsync(
    string topic,
    string payload,
    bool retained = false)
    {
        var message = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload)
            .WithRetainFlag(retained)
            .WithQualityOfServiceLevel(
                MqttQualityOfServiceLevel.AtLeastOnce)
            .Build();

        await _client.PublishAsync(message);
    }
}