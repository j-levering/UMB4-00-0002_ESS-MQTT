using Crestron.SimplSharp;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Diagnostics;
using MQTTnet.Formatter;
using Newtonsoft.Json.Linq;
using Rmc4.MqttOccupancy.Domain;
using System;
using System.Collections.Generic;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rmc4.MqttOccupancy.Services
{
    public enum MqttProtocol { V311, V500 }
    public enum EventAction { Increment, Decrement, Connect, Trigger }

    public sealed class CameraEventTopic
    {
        public string CameraId { get; set; }
        public string Topic { get; set; }
        public EventAction Action { get; set; }
    }

    public sealed class MqttSettings
    {
        public string Host { get; set; }
        public int Port { get; set; } = 8883;
        public bool UseTls { get; set; } = true;
        public string Username { get; set; }
        public string Password { get; set; }
        public MqttProtocol ProtocolVersion { get; set; } = MqttProtocol.V311;

        // Camera configurations
        public List<CameraConfiguration> Cameras { get; } = new List<CameraConfiguration>();

        // Built topic mappings (topic -> event)
        public Dictionary<string, CameraEventTopic> EventTopics { get; } =
            new Dictionary<string, CameraEventTopic>(StringComparer.Ordinal);

        // Optional retained total topic
        public string CurrentTotalTopic { get; set; }

        /// <summary>
        /// Builds the MQTT event topic mappings from camera configurations.
        /// </summary>
        public void BuildEventTopics()
        {
            EventTopics.Clear();

            foreach (var camera in Cameras)
            {
                // Increment topic (object in scene)
                if (!string.IsNullOrEmpty(camera.IncrementTopic))
                {
                    EventTopics[camera.IncrementTopic] =
                        new CameraEventTopic { CameraId = camera.CameraId, Action = EventAction.Increment };
                }

                // Decrement topic (object out of scene)
                if (!string.IsNullOrEmpty(camera.DecrementTopic))
                {
                    EventTopics[camera.DecrementTopic] =
                        new CameraEventTopic { CameraId = camera.CameraId, Action = EventAction.Decrement };
                }
            }
        }
    }

    public sealed class CrestronMqttLogger : IMqttNetLogger
    {
        public MqttNetLogLevel MinimumLogLevel { get; set; } = MqttNetLogLevel.Info;
        public bool IsEnabled => true;

        public void Publish(MqttNetLogLevel level, string source, string message, object[] parameters, Exception exception)
        {
            //if (level < MinimumLogLevel) return;
            //ErrorLog.Notice("[MQTT] [{0}] {1}: {2}", level, source, message);

            // if (source.Contains("PacketDispatcher") || source.Contains("MqttPacketBusyWait"))
            //     return;

            var logMessage = $"[MQTT] [{level}] {source}: {message}";
            if (parameters != null && parameters.Length > 0)
            {
                logMessage = string.Format(logMessage, parameters);
            }

            CrestronConsole.PrintLine(logMessage);

            if (exception != null)
            {
                CrestronConsole.PrintLine($"[MQTT] Exception: {exception.Message}");
                if (exception.InnerException != null)
                    CrestronConsole.PrintLine($"[MQTT] Inner: {exception.InnerException.Message}");
            }
        }
    }

    public sealed class MqttService : IDisposable
    {
        public bool DebugMode { get; set; } = false;
        private readonly MqttSettings _cfg;
        private readonly OccupancyTracker _tracker;  // Legacy: primary tracker for backward compatibility
        private readonly ZoneManager _zoneManager;   // Zone-aware tracker
        private readonly Dictionary<string, string> _cameraIdMap;  // Maps camera IDs to their zones
        private readonly IMqttClient _client;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly CrestronMqttLogger _logger;

        public MqttService(MqttSettings cfg, OccupancyTracker tracker)
            : this(cfg, tracker, null, null)
        {
        }

        public MqttService(MqttSettings cfg, OccupancyTracker tracker, ZoneManager zoneManager, Dictionary<string, string> cameraIdMap)
        {
            _cfg = cfg;
            _tracker = tracker;
            _zoneManager = zoneManager;
            _cameraIdMap = cameraIdMap ?? new Dictionary<string, string>();
            _logger = new CrestronMqttLogger();
            var factory = new MqttFactory(_logger);
            _client = factory.CreateMqttClient();

            _client.ApplicationMessageReceivedAsync += OnMessageAsync;
            _client.DisconnectedAsync += async e =>
            {
                CrestronConsole.PrintLine($"[MQTT] Disconnected: {e.Reason}. Reconnecting in 3s...\r\n");
                await Task.Delay(3000, _cts.Token).ConfigureAwait(false);
                try { await ConnectAsync(_cts.Token).ConfigureAwait(false); } catch { }
            };
        }

        public void SetLogLevel(MqttNetLogLevel level)
        {
            _logger.MinimumLogLevel = level;
            CrestronConsole.PrintLine($"[MQTT] Log level set to: {level}\r\n");
        }

        public async Task StartAsync()
        {
            await ConnectAsync(_cts.Token).ConfigureAwait(false);

            foreach (var kvp in _cfg.EventTopics)
            {
                await _client.SubscribeAsync(new MqttTopicFilterBuilder()
                    .WithTopic(kvp.Key)
                    .WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.ExactlyOnce)
                    .Build()).ConfigureAwait(false);
                CrestronConsole.PrintLine($"[MQTT] Subscribed: {kvp.Key} (Camera: {kvp.Value.CameraId})");
            }

            if (!string.IsNullOrEmpty(_cfg.CurrentTotalTopic))
            {
                await _client.SubscribeAsync(new MqttTopicFilterBuilder()
                    .WithTopic(_cfg.CurrentTotalTopic)
                    .WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.ExactlyOnce)
                    .Build()).ConfigureAwait(false);
                CrestronConsole.PrintLine($"[MQTT] Subscribed: {_cfg.CurrentTotalTopic}");
            }

            CrestronConsole.PrintLine("[MQTT] Connected + subscriptions active.");
        }

        private async Task ConnectAsync(CancellationToken ct)
        {
            var builder = new MqttClientOptionsBuilder()
                .WithClientId("rmc4-" + Guid.NewGuid().ToString("N"))
                .WithTcpServer(_cfg.Host, _cfg.Port)
                .WithCleanSession()
                .WithKeepAlivePeriod(TimeSpan.FromSeconds(45));

            if (!string.IsNullOrEmpty(_cfg.Username))
                builder = builder.WithCredentials(_cfg.Username, _cfg.Password);

            // v4.3+ TLS API (no obsolete types)
            builder = builder.WithTlsOptions(o =>
            {
                if (_cfg.UseTls)
                {
                    o.UseTls(true);
                    o.WithSslProtocols(SslProtocols.Tls12);
                    // In production keep these strict and ensure broker cert CN/SAN matches host. [8](https://github.com/anpin/cmqtt)
                    o.WithAllowUntrustedCertificates(true);             // TEMP: accept untrusted
                    o.WithIgnoreCertificateChainErrors(true);           // TEMP: accept self-signed
                    o.WithIgnoreCertificateRevocationErrors(true);

                    // have not been able to get cert validation working properly
                    o.WithCertificateValidationHandler(_ => true);      // TEMP: accept all
                    /*o.WithCertificateValidationHandler(ctx =>
                    {
                        try
                        {
                            // ctx.Certificate is the SERVER cert from Mosquitto
                            var serverCert = new X509Certificate2(ctx.Certificate);

                            // Load your private CA (PEM or DER). If PEM, ensure it is a single cert.
                            var ca = new X509Certificate2(@"\NVRAM\certs\broker-ca.crt");

                            using (var chain = new X509Chain())
                            {
                                chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                                chain.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority;
                                chain.ChainPolicy.ExtraStore.Add(ca);

                                var ok = chain.Build(serverCert);
                                CrestronConsole.PrintLine($"[MQTT] TLS cert validation result: {ok}");
                                // Optional: enforce hostname match (recommended)
                                // For test labs you can skip when connecting by IP that is in SAN.
                                // Implement a simple check on serverCert.GetNameInfo(X509NameType.DnsName, false)

                                return ok;
                            }
                        }
                        catch 
                        {
                            CrestronConsole.PrintLine("[MQTT] TLS cert validation exception.");
                            return false; 
                        }
                    });*/
                }
                else
                {
                    o.UseTls(false);
                }
            });

            builder = (_cfg.ProtocolVersion == MqttProtocol.V500)
                ? builder.WithProtocolVersion(MqttProtocolVersion.V500)
                : builder.WithProtocolVersion(MqttProtocolVersion.V311);

            await _client.ConnectAsync(builder.Build(), ct).ConfigureAwait(false);
        }

        private async Task OnMessageAsync(MqttApplicationMessageReceivedEventArgs e)
        {
            try
            {
                var topic = e.ApplicationMessage.Topic ?? string.Empty;
                
                var payload = e.ApplicationMessage.PayloadSegment.Array == null
                    ? string.Empty
                    : Encoding.UTF8.GetString(
                        e.ApplicationMessage.PayloadSegment.Array,
                        e.ApplicationMessage.PayloadSegment.Offset,
                        e.ApplicationMessage.PayloadSegment.Count);

                // Optional retained total
                if (!string.IsNullOrEmpty(_cfg.CurrentTotalTopic) &&
                    topic.Equals(_cfg.CurrentTotalTopic, StringComparison.OrdinalIgnoreCase))
                {
                    if (int.TryParse(payload.Trim(), out var v))
                    {
                        _tracker.Override(v);
                        CrestronConsole.PrintLine($"[MQTT] Area occupancy override: {v}");
                        return;
                    }
                    var maybe = TryExtractIntFromJson(payload, "occupancy");
                    if (maybe.HasValue)
                    {
                        _tracker.Override(maybe.Value);
                        CrestronConsole.PrintLine($"[MQTT] Area occupancy override: {maybe.Value}");
                    }
                    return;
                }

                if(DebugMode) CrestronConsole.PrintLine($"[MQTT] Message received on topic: {topic}");
                if(DebugMode) CrestronConsole.PrintLine($"[MQTT] Payload: {payload}");

                // Axis events: only act when "message.data.active" == "1" (or true)
                bool becameActive = IsAxisActiveEvent(payload);
                if(DebugMode) CrestronConsole.PrintLine($"[MQTT] becameActive: {becameActive}");
                //if (!becameActive) return;        // remove filter for debugging

                if (_cfg.EventTopics.TryGetValue(topic, out var eventTopic))
                {
                    if(DebugMode) CrestronConsole.PrintLine($"[MQTT] Found event topic. Camera: {eventTopic.CameraId}, Action: {eventTopic.Action}");
                    if(DebugMode) CrestronConsole.PrintLine($"[MQTT] Area occupancy before action: {_tracker.Current}");

                    // Update legacy tracker
                    if (eventTopic.Action == EventAction.Increment) 
                    {
                        _tracker.Increment();
                        if(DebugMode) CrestronConsole.PrintLine($"[MQTT] Incremented. New area occupancy: {_tracker.Current}");
                    }
                    else if (eventTopic.Action == EventAction.Decrement)
                    {
                        if(DebugMode) CrestronConsole.PrintLine($"[MQTT] About to decrement from {_tracker.Current}");
                        _tracker.Decrement();
                        if(DebugMode) CrestronConsole.PrintLine($"[MQTT] Decremented. New area occupancy: {_tracker.Current}");
                    }
                    else if (eventTopic.Action == EventAction.Connect) CrestronConsole.PrintLine($"[MQTT] Camera {eventTopic.CameraId} connected\r\n");
                    else if (eventTopic.Action == EventAction.Trigger) CrestronConsole.PrintLine($"[MQTT] Camera {eventTopic.CameraId} trigger\r\n");

                    // Update all zones this camera belongs to
                    if (_zoneManager != null && !string.IsNullOrEmpty(eventTopic.CameraId))
                    {
                        var zonesForCamera = _zoneManager.GetZonesForCamera(eventTopic.CameraId);
                        foreach (var zoneId in zonesForCamera)
                        {
                            var zone = _zoneManager.GetZone(zoneId);
                            if (zone != null)
                            {
                                if (eventTopic.Action == EventAction.Increment)
                                {
                                    zone.Tracker.Increment();
                                    if (DebugMode) CrestronConsole.PrintLine($"[MQTT] Zone '{zoneId}' occupancy incremented to: {zone.Tracker.Current}");
                                }
                                else if (eventTopic.Action == EventAction.Decrement)
                                {
                                    zone.Tracker.Decrement();
                                    if (DebugMode) CrestronConsole.PrintLine($"[MQTT] Zone '{zoneId}' occupancy decremented to: {zone.Tracker.Current}");
                                }
                            }
                        }
                    }
                }
                else
                {
                    if(DebugMode) CrestronConsole.PrintLine($"[MQTT] Topic not found in EventTopics: {topic}");
                }
            }
            catch (Exception ex)
            {
                CrestronConsole.PrintLine("OnMessage error: " + ex.Message);
                CrestronConsole.PrintLine("OnMessage error stack: " + ex.StackTrace);
            }

            await Task.CompletedTask;
        }

        private static bool IsAxisActiveEvent(string json)
        {
            try
            {
                var jo = JObject.Parse(json);
                var token = jo.SelectToken("message.data.active");
                if (token == null) return false;

                var s = token.ToString().Trim();
                if (s == "1") return true;
                if (bool.TryParse(s, out var b)) return b;
            }
            catch { /* ignore non‑JSON payloads */ }
            return false;
        }

        private static int? TryExtractIntFromJson(string json, string propertyName)
        {
            try
            {
                var jo = JObject.Parse(json);
                var t = jo.SelectToken(propertyName);
                if (t != null && int.TryParse(t.ToString(), out var v)) return v;
            }
            catch { }
            return null;
        }

        public void Dispose()
        {
            try { _cts.Cancel(); } catch { }
            try { _client?.Dispose(); } catch { }
        }
    }
}