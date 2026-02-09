//#if UI_DEMO
using Crestron.SimplSharpPro;
using Crestron.SimplSharpPro.DeviceSupport;
using Crestron.SimplSharpPro.UI;

namespace Rmc4.MqttOccupancy.Ui
{
    public sealed class UiBinding
    {
        private readonly uint _ipid;
        private readonly CrestronControlSystem _controlSystem;
        private BasicTriListWithSmartObject _panel;

        // Example: string join 1 shows occupancy; analog join 1 carries value
        private const uint STR_JOIN = 1;
        private const uint ANA_JOIN = 1;

        public UiBinding(uint deviceId, CrestronControlSystem controlSystem)  /* IPID in hex, e.g., 0x03 */
        {
            _ipid = deviceId;
            _controlSystem = controlSystem;
        }

        public void Initialize()
        {
            // If you already have the panel device created elsewhere, use that instance instead.
            _panel = new XpanelForSmartGraphics(_ipid, _controlSystem) { Description = "UI Panel" };
            _panel.OnlineStatusChange += (d, a) => { /* optional */ };
            _panel.Register();
        }

        public void UpdateOccupancy(ushort value)
        {
            if (_panel == null) return;
            _panel.UShortInput[ANA_JOIN].UShortValue = value;
            _panel.StringInput[STR_JOIN].StringValue = value.ToString();
        }
    }
}
//#endif