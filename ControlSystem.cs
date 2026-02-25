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
        private AggregateOccupancyTracker _tracker;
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
                // 1) Domain: occupancy logic with multiple cameras
                _tracker = new AggregateOccupancyTracker();

                // Register cameras with their max thresholds
                _tracker.RegisterCamera("Camera-Entrance", maxThreshold: 50);
                _tracker.RegisterCamera("Camera-Exit", maxThreshold: 50);
                _tracker.RegisterCamera("Camera-Main", maxThreshold: 100);

                _tracker.TotalChanged += value =>
                {
                    CrestronConsole.PrintLine($"[Occupancy] Total: {value}");
                    _ui?.UpdateOccupancy(value);
                };

                _tracker.CameraOccupancyChanged += (cameraId, count) =>
                {
                    if (_mqtt.DebugMode)
                        CrestronConsole.PrintLine($"[Occupancy] {cameraId}: {count}");
                };

                // 2) MQTT service (configure your broker / topics here)
                _mqttSettings = new MqttSettings
                {
                    Host = "192.168.40.2",
                    Port = 29241,
                    UseTls = true,
                    Username = "client",
                    Password = "M!dp01nt2014",
                    ProtocolVersion = MqttProtocol.V311,

                    // MQTT Topics: now includes camera ID
                    EventTopics =
                    {
                        { "axis/B8A44FBAFFD3/event/tns:axis/CameraApplicationPlatform/ObjectAnalytics/Device2Scenario1", 
                            new CameraEventTopic { CameraId = "Camera-Entrance", Action = EventAction.Decrement } },
                        { "axis/B8A44FBAFFD3/event/tns:axis/CameraApplicationPlatform/ObjectAnalytics/Device2Scenario2", 
                            new CameraEventTopic { CameraId = "Camera-Entrance", Action = EventAction.Increment } },
                        { "axis/B8A44FBAFFD3/event/tns:onvif/Device/tns:axis/IO/VirtualPort/$source/port/1", 
                            new CameraEventTopic { CameraId = "Camera-Entrance", Action = EventAction.Trigger } },
                        { "axis/B8A44FBAFFD3/event/connection", 
                            new CameraEventTopic { CameraId = "Camera-Entrance", Action = EventAction.Connect } }
                    },

                    CurrentTotalTopic = null
                };

                _mqtt = new MqttService(_mqttSettings, _tracker);
                Task.Run(_mqtt.StartAsync);

                // 3) UI binding
                _ui = new Ui.UiBinding(deviceId: 0x03, this);
                _ui.Initialize();
                _ui.UpdateOccupancy(_tracker.Total);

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
                    if (_mqtt == null)
                    {
                        CrestronConsole.PrintLine("MQTT broker is currently stopped.");
                    }
                    else
                    {
                        CrestronConsole.PrintLine("MQTT broker is currently running.");
                    }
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
                CrestronConsole.PrintLine($"Current Occupancy (Total): {_tracker.Total}");
                
                var cameraCounts = _tracker.CameraCounts;
                foreach (var kvp in cameraCounts)
                {
                    CrestronConsole.PrintLine($"  {kvp.Key}: {kvp.Value}");
                }

                if (string.IsNullOrEmpty(args))
                {
                    CrestronConsole.PrintLine("MqttOccStat [set <camera-id> <value>]", "");
                    return;
                }
                else
                {
                    string[] strArgs = args.Split(' ');
                    if (strArgs[0].Equals("set", StringComparison.OrdinalIgnoreCase) && strArgs.Length >= 3)
                    {
                        string cameraId = strArgs[1];
                        int value = int.Parse(strArgs[2]);
                        
                        if (_tracker.TryGetCamera(cameraId, out var camera))
                        {
                            camera.Override(value);
                            CrestronConsole.PrintLine($"Camera '{cameraId}' occupancy set to: {value}");
                        }
                        else
                        {
                            CrestronConsole.PrintLine($"Camera '{cameraId}' not found.");
                        }
                        return;
                    }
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
                CrestronConsole.PrintLine(" Event Topics:");
                foreach (var topic in _mqttSettings.EventTopics)
                {
                    CrestronConsole.PrintLine($"  {topic.Key}");
                    CrestronConsole.PrintLine($"    => Camera: {topic.Value.CameraId}, Action: {topic.Value.Action}");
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
                    CrestronConsole.PrintLine("MqttDebug <on>|<off>|<status>|<log> [<log level>]", "");
                    return;
                }
                if (args.Equals("on", StringComparison.OrdinalIgnoreCase))
                {
                    if (_mqtt != null)
                    {
                        _mqtt.DebugMode = true;
                        CrestronConsole.PrintLine("MQTT debug enabled.");
                    }
                    return;
                }
                if (args.Equals("off", StringComparison.OrdinalIgnoreCase))
                {
                    if (_mqtt != null)
                    {
                        _mqtt.DebugMode = false;
                        CrestronConsole.PrintLine("MQTT debug disabled.");
                    }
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
                    {
                        Enum.TryParse(strArgs[1], true, out level);
                    }
                    if (_mqtt != null)
                    {
                        _mqtt.SetLogLevel(level);
                    }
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