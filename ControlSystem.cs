using Crestron.SimplSharp;
using Crestron.SimplSharpPro;
using Crestron.SimplSharpPro.CrestronThread;
using Rmc4.MqttOccupancy.Domain;
using Rmc4.MqttOccupancy.Properties;
using Rmc4.MqttOccupancy.Services;
using System;
using System.Collections.Generic;
using System.Runtime;
using System.Threading.Tasks;
using static System.Windows.Forms.VisualStyles.VisualStyleElement;
using MQTTnet.Diagnostics;

namespace Rmc4.MqttOccupancy
{
    public class ControlSystem : CrestronControlSystem
    {
        private MqttService _mqtt;
        private OccupancyTracker _tracker;  // Single tracker for area occupancy
        private MqttSettings _mqttSettings;

        private Ui.UiBinding _ui;

        public ControlSystem() : base()
        {
            Thread.MaxNumberOfUserThreads = 20;
            CrestronConsole.AddNewConsoleCommand(MqttCommand, "mqtt", "mqtt <connect|count|props|debug> [args]", ConsoleAccessLevelEnum.AccessOperator);
        }

        public override void InitializeSystem()
        {
            try
            {
                // 1) Single tracker for area occupancy
                _tracker = new OccupancyTracker();

                // 2) MQTT service configuration
                _mqttSettings = new MqttSettings
                {
                    Host = "192.168.40.2",
                    Port = 29241,
                    UseTls = true,
                    Username = "client",
                    Password = "M!dp01nt2014",
                    ProtocolVersion = MqttProtocol.V311,
                    CurrentTotalTopic = null
                };

                // Configure cameras (for event routing, not per-camera tracking)
                _mqttSettings.Cameras.Add(new CameraConfiguration
                {
                    CameraId = "ESMS-Entrance",
                    MacAddress = "B8A44FBAFFD3",
                    IncrementTopic = "axis/B8A44FBAFFD3/event/tns:axis/CameraApplicationPlatform/ObjectAnalytics/Device2Scenario1",
                    DecrementTopic = "axis/B8A44FBAFFD3/event/tns:axis/CameraApplicationPlatform/ObjectAnalytics/Device2Scenario2"
                });

                _mqttSettings.Cameras.Add(new CameraConfiguration
                {
                    CameraId = "ESMS-Rear",
                    MacAddress = "B8A44FB53EF3",
                    IncrementTopic = "axis/B8A44FB53EF3/event/tns:axis/CameraApplicationPlatform/ObjectAnalytics/Device1Scenario1",
                    DecrementTopic = "axis/B8A44FB53EF3/event/tns:axis/CameraApplicationPlatform/ObjectAnalytics/Device1Scenario2"
                });

                _mqttSettings.Cameras.Add(new CameraConfiguration
                {
                    CameraId = "IDF-Entrance",
                    MacAddress = "B8A44F828D84",
                    IncrementTopic = "axis/B8A44F828D84/event/tns:axis/CameraApplicationPlatform/ObjectAnalytics/Device1Scenario1",
                    DecrementTopic = "axis/B8A44F828D84/event/tns:axis/CameraApplicationPlatform/ObjectAnalytics/Device1Scenario2"
                });

                // Build event topic mappings from camera configs
                _mqttSettings.BuildEventTopics();

                _tracker.OccupancyChanged += value =>
                {
                    CrestronConsole.PrintLine($"[Occupancy] Area Total: {value}");
                    _ui?.UpdateOccupancy(value);
                };

                _mqtt = new MqttService(_mqttSettings, _tracker);
                Task.Run(_mqtt.StartAsync);

                // 3) UI binding
                _ui = new Ui.UiBinding(deviceId: 0x03, this);
                _ui.Initialize();
                _ui.UpdateOccupancy(_tracker.Current);

                CrestronConsole.PrintLine("System initialized.");
            }
            catch (Exception ex)
            {
                CrestronConsole.PrintLine("InitializeSystem error: " + ex.Message);
            }
        }

        void ControlSystem_ControllerProgramEventHandler(eProgramStatusEventType status)
        {
            switch (status)
            {
                case eProgramStatusEventType.Stopping:
                    _mqtt?.Dispose();
                    break;
            }
        }

        private void MqttCommand(string args)
        {
            try
            {
                if (string.IsNullOrEmpty(args))
                {
                    CrestronConsole.PrintLine("mqtt <connect|count|props|debug> [args]");
                    return;
                }

                string[] tokens = args.Split(new[] { ' ' }, 2, StringSplitOptions.None);
                string subcommand = tokens[0].ToLower();
                string subargs = tokens.Length > 1 ? tokens[1] : string.Empty;

                switch (subcommand)
                {
                    case "connect":
                        MqttConnect(subargs);
                        break;
                    case "count":
                        MqttCount(subargs);
                        break;
                    case "props":
                        MqttProps(subargs);
                        break;
                    case "debug":
                        MqttDebug(subargs);
                        break;
                    default:
                        CrestronConsole.PrintLine($"Unknown mqtt subcommand: {subcommand}");
                        CrestronConsole.PrintLine("mqtt <connect|occupancy|props|debug> [args]");
                        break;
                }
            }
            catch (Exception ex)
            {
                CrestronConsole.PrintLine("mqtt command error: " + ex.Message);
            }
        }

        private void MqttConnect(string args)
        {
            try
            {
                if (string.IsNullOrEmpty(args))
                {
                    CrestronConsole.PrintLine(_mqtt == null ? "MQTT broker is currently stopped." : "MQTT broker is currently running.");
                    CrestronConsole.PrintLine("mqtt connect <start>|<stop>");
                    return;
                }
                if (args.Equals("stop", StringComparison.OrdinalIgnoreCase))
                {
                    CrestronConsole.PrintLine("Stopping MQTT broker connection...");
                    _mqtt?.Dispose();
                    _mqtt = null;
                    return;
                }
                if (args.Equals("start", StringComparison.OrdinalIgnoreCase))
                {
                    if (_mqtt == null)
                    {
                        CrestronConsole.PrintLine("Connecting to MQTT broker...");
                        _mqtt = new MqttService(_mqttSettings, _tracker);
                        Task.Run(_mqtt.StartAsync);
                    }
                    else
                    {
                        CrestronConsole.PrintLine("MQTT service is already running.");
                    }
                    return;
                }
                if (args.Equals("status", StringComparison.OrdinalIgnoreCase))
                {
                    CrestronConsole.PrintLine(_mqtt == null ? "MQTT broker is currently stopped." : "MQTT broker is currently running.");
                    return;
                }
            }
            catch (Exception ex)
            {
                CrestronConsole.PrintLine("mqtt connect error: " + ex.Message);
            }
        }

        private void MqttCount(string args)
        {
            try
            {
                CrestronConsole.PrintLine($"Area Occupancy Count: {_tracker.Current}");

                if (string.IsNullOrEmpty(args))
                {
                    CrestronConsole.PrintLine("mqtt count [set <value>]");
                    return;
                }

                string[] strArgs = args.Split(' ');
                if (strArgs[0].Equals("set", StringComparison.OrdinalIgnoreCase) && strArgs.Length >= 2)
                {
                    int value = int.Parse(strArgs[1]);
                    _tracker.Override(value);
                    CrestronConsole.PrintLine($"Area occupancy count set to: {value}");
                }
            }
            catch (Exception ex)
            {
                CrestronConsole.PrintLine("mqtt occupancy count error: " + ex.Message);
            }
        }

        private void MqttProps(string args)
        {
            try
            {
                CrestronConsole.PrintLine("MQTT Properties:");
                CrestronConsole.PrintLine($" Host: {_mqttSettings.Host}");
                CrestronConsole.PrintLine($" Port: {_mqttSettings.Port}");
                CrestronConsole.PrintLine($" Use TLS: {_mqttSettings.UseTls}");
                CrestronConsole.PrintLine($" Protocol Version: {_mqttSettings.ProtocolVersion}");
                CrestronConsole.PrintLine(" Cameras:");
                foreach (var cam in _mqttSettings.Cameras)
                {
                    CrestronConsole.PrintLine($"  {cam.CameraId} ({cam.MacAddress})");
                }
                CrestronConsole.PrintLine($" Current Total Topic: {_mqttSettings.CurrentTotalTopic ?? "None"}");

                if (!string.IsNullOrEmpty(args))
                {
                    string[] strArgs = args.Split(' ');
                    if (strArgs[0].Equals("host", StringComparison.OrdinalIgnoreCase))
                    {
                        _mqttSettings.Host = strArgs[1];
                        CrestronConsole.PrintLine($"MQTT Host set to: {_mqttSettings.Host}");
                        return;
                    }
                    if (strArgs[0].Equals("port", StringComparison.OrdinalIgnoreCase))
                    {
                        _mqttSettings.Port = int.Parse(strArgs[1]);
                        CrestronConsole.PrintLine($"MQTT Port set to: {_mqttSettings.Port}");
                        return;
                    }
                    CrestronConsole.PrintLine("Settings modified. Please use `mqtt connect stop/start` to apply new settings.");
                }
            }
            catch (Exception ex)
            {
                CrestronConsole.PrintLine("mqtt props error: " + ex.Message);
            }
        }

        private void MqttDebug(string args)
        {
            try
            {
                if (string.IsNullOrEmpty(args))
                {
                    CrestronConsole.PrintLine($"MQTT debug is currently: {(_mqtt?.DebugMode ?? false ? "ON" : "OFF")}");
                    CrestronConsole.PrintLine("mqtt debug <on>|<off>|<log> [<log level>]");
                    return;
                }
                if (args.Equals("on", StringComparison.OrdinalIgnoreCase))
                {
                    if (_mqtt != null) _mqtt.DebugMode = true;
                    CrestronConsole.PrintLine("MQTT debug enabled.");
                    return;
                }
                if (args.Equals("off", StringComparison.OrdinalIgnoreCase))
                {
                    if (_mqtt != null) _mqtt.DebugMode = false;
                    CrestronConsole.PrintLine("MQTT debug disabled.");
                    return;
                }
                if (args.Equals("status", StringComparison.OrdinalIgnoreCase))
                {
                    CrestronConsole.PrintLine($"MQTT debug is currently: {(_mqtt?.DebugMode ?? false ? "ON" : "OFF")}");
                    return;
                }
                if (args.StartsWith("log", StringComparison.OrdinalIgnoreCase))
                {
                    string[] strArgs = args.Split(' ');
                    MqttNetLogLevel level = MqttNetLogLevel.Info;
                    if (strArgs.Length > 1)
                        Enum.TryParse(strArgs[1], true, out level);
                    _mqtt?.SetLogLevel(level);
                    return;
                }
            }
            catch (Exception ex)
            {
                CrestronConsole.PrintLine("mqtt debug error: " + ex.Message);
            }
        }
    }
}