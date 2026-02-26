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
            CrestronConsole.AddNewConsoleCommand(MqttConnect, "MqttConnect", "MqttConnect", ConsoleAccessLevelEnum.AccessOperator);
            CrestronConsole.AddNewConsoleCommand(MqttOccStat, "MqttOccStat", "MqttOccStat", ConsoleAccessLevelEnum.AccessOperator);
            CrestronConsole.AddNewConsoleCommand(MqttProps, "MqttProps", "MqttProps", ConsoleAccessLevelEnum.AccessOperator);
            CrestronConsole.AddNewConsoleCommand(MqttDebug, "MqttDebug", "MqttDebug", ConsoleAccessLevelEnum.AccessOperator);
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

        private void MqttConnect(string args)
        {
            try
            {
                if (string.IsNullOrEmpty(args))
                {
                    CrestronConsole.PrintLine("MqttConnect <start>|<stop>|<status>");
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
                CrestronConsole.PrintLine("MqttConnect error: " + ex.Message);
            }
        }

        private void MqttOccStat(string args)
        {
            try
            {
                CrestronConsole.PrintLine($"Area Occupancy: {_tracker.Current}");

                if (string.IsNullOrEmpty(args))
                {
                    CrestronConsole.PrintLine("MqttOccStat [set <value>]");
                    return;
                }

                string[] strArgs = args.Split(' ');
                if (strArgs[0].Equals("set", StringComparison.OrdinalIgnoreCase) && strArgs.Length >= 2)
                {
                    int value = int.Parse(strArgs[1]);
                    _tracker.Override(value);
                    CrestronConsole.PrintLine($"Area occupancy set to: {value}");
                }
            }
            catch (Exception ex)
            {
                CrestronConsole.PrintLine("MqttOccStat error: " + ex.Message);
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
                    CrestronConsole.PrintLine("Settings modified. Please use `MqttConnect stop/start` to apply new settings.");
                }
            }
            catch (Exception ex)
            {
                CrestronConsole.PrintLine("MqttProps error: " + ex.Message);
            }
        }

        private void MqttDebug(string args)
        {
            try
            {
                if (string.IsNullOrEmpty(args))
                {
                    CrestronConsole.PrintLine($"MQTT debug is currently: {(_mqtt?.DebugMode ?? false ? "ON" : "OFF")}");
                    CrestronConsole.PrintLine("MqttDebug <on>|<off>|<status>|<log> [<log level>]");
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
                    if (_mqtt != null)
                        _mqtt.SetLogLevel(level);
                    return;
                }
            }
            catch (Exception ex)
            {
                CrestronConsole.PrintLine("MqttDebug error: " + ex.Message);
            }
        }
    }
}