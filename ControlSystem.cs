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
        private OccupancyTracker _tracker;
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
                // 1) Domain: occupancy logic
                _tracker = new OccupancyTracker();
                _tracker.OccupancyChanged += value =>
                {
                    CrestronConsole.PrintLine($"[Occupancy] Now: {value}");
                    _ui?.UpdateOccupancy(value);
                };

                // 2) MQTT service (configure your broker / topics here)
                _mqttSettings = new MqttSettings
                {
                    // Host = "10.34.8.61",
                    Host = "192.168.40.2",
                    Port = 29241,
                    UseTls = true,
                    // If broker requires creds, set below:
                    Username = "client",      // e.g., "clientuser"
                    Password = "M!dp01nt2014",      // e.g., "password"
                    ProtocolVersion = MqttProtocol.V311,

                    // MQTT Topics
                    EventTopics =
                    {
                        // Need to decide which scenario is IN vs OUT:
                        { "axis/B8A44FBAFFD3/event/tns:axis/CameraApplicationPlatform/ObjectAnalytics/Device2Scenario1", EventAction.Decrement },
                        { "axis/B8A44FBAFFD3/event/tns:axis/CameraApplicationPlatform/ObjectAnalytics/Device2Scenario2", EventAction.Increment },
                        { "axis/B8A44FBAFFD3/event/tns:onvif/Device/tns:axis/IO/VirtualPort/$source/port/1", EventAction.Trigger},
                        { "axis/B8A44FBAFFD3/event/connection", EventAction.Connect }
                    },

                    // Optional: if you add a retained current total later, set it here:
                    CurrentTotalTopic = null // e.g., "site/room1/occupancy/current"
                };

                _mqtt = new MqttService(_mqttSettings, _tracker);
                Task.Run(_mqtt.StartAsync);

                // 3) UI binding
                _ui = new Ui.UiBinding(deviceId: 0x03 /* IPID of panel in hex */, this);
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
                CrestronConsole.PrintLine($"Current Occupancy: {_tracker.Current}");
                if (string.IsNullOrEmpty(args))
                {
                    CrestronConsole.PrintLine("MqttOccStat [get] | [set <value>]");
                    return;
                }
                else
                {
                    string[] strArgs = args.Split(' ');
                    if (strArgs[0].Equals("set", StringComparison.OrdinalIgnoreCase))
                    {
                        _tracker.Override(int.Parse(strArgs[1]));
                        CrestronConsole.PrintLine($"Occupancy value set to:{strArgs[1]}");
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
                    CrestronConsole.PrintLine($"  Topic Suffix: {topic.Key} => Action: {topic.Value}");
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
                    CrestronConsole.PrintLine("Settings modified. Please use `Mqttconn` to stop and re-start the connection to use new settings.");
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
                    CrestronConsole.PrintLine($"MQTT debug is currently: {(_mqtt.DebugMode ? "ON" : "OFF")}");
                    CrestronConsole.PrintLine("MqttDebug <on>|<off>|<status>|<log> [<log level>]");
                    return;
                }
                if (args.Equals("on", StringComparison.OrdinalIgnoreCase))
                {
                    _mqtt.DebugMode = true;
                    CrestronConsole.PrintLine("MQTT debug enabled.");
                    return;
                }
                if (args.Equals("off", StringComparison.OrdinalIgnoreCase))
                {
                    _mqtt.DebugMode = false;
                    CrestronConsole.PrintLine("MQTT debug disabled.");
                    return;
                }
                if (args.Equals("status", StringComparison.OrdinalIgnoreCase))
                {
                    CrestronConsole.PrintLine($"MQTT debug is currently: {(_mqtt.DebugMode ? "ON" : "OFF")}");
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