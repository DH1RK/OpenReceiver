using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using MQTTnet;
using Serilog;

namespace opentuner.MediaSources.WbSdr
{
    // What a PlutoSDR with the Tezuka firmware publishes about itself over MQTT (#398): the last value of every topic under
    // "state/". Only subscribes, nothing is sent to the box. Without a broker (other firmware) it just stays empty.
    public sealed class SdrTelemetry : IDisposable
    {
        private const int Port = 1883;
        private const int RetryMs = 10000;

        private readonly ConcurrentDictionary<string, string> _values = new ConcurrentDictionary<string, string>();
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private readonly string _host;
        private volatile bool _connected;

        public SdrTelemetry(string host)
        {
            _host = host.Trim();
            Task.Run(Run);
        }

        public bool Connected => _connected;

        // the topic without "state/", "" if the box has not sent it
        public string Value(string topic) => _values.TryGetValue(topic, out string value) ? value : "";

        private async Task Run()
        {
            bool reported = false;
            using (IMqttClient client = new MqttClientFactory().CreateMqttClient())
            {
                client.ApplicationMessageReceivedAsync += message =>
                {
                    string topic = message.ApplicationMessage.Topic;
                    if (topic.StartsWith("state/"))
                        _values[topic.Substring(6)] = (message.ApplicationMessage.ConvertPayloadToString() ?? "").Trim();
                    return Task.CompletedTask;
                };

                while (!_stop.IsCancellationRequested)
                {
                    try
                    {
                        if (!client.IsConnected)
                        {
                            _connected = false;
                            var options = new MqttClientOptionsBuilder().WithTcpServer(_host, Port)
                                .WithClientId("OpenReceiver-" + Guid.NewGuid().ToString("N").Substring(0, 8))
                                .WithCleanSession().WithTimeout(TimeSpan.FromSeconds(5)).Build();
                            await client.ConnectAsync(options, _stop.Token);
                            await client.SubscribeAsync("state/#", cancellationToken: _stop.Token);
                            Log.Information("SDR telemetry: connected to " + _host);
                            reported = false;
                        }
                        _connected = true;
                    }
                    catch (Exception ex) when (!_stop.IsCancellationRequested)
                    {
                        if (!reported)
                            Log.Information("SDR telemetry: no MQTT at " + _host + " (only the Tezuka firmware has it): " + ex.Message);
                        reported = true;
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    try { await Task.Delay(RetryMs, _stop.Token); }
                    catch (OperationCanceledException) { break; }
                }

                _connected = false;
                try
                {
                    if (client.IsConnected)
                        await client.DisconnectAsync();
                }
                catch (Exception ex)
                {
                    Log.Debug(ex, "SDR telemetry: disconnect");
                }
            }
        }

        public void Dispose() => _stop.Cancel();
    }
}
