namespace Rmc4.MqttOccupancy.Domain
{
    public sealed class Zone
    {
        public string ZoneId { get; set; }
        public uint JoinIndex { get; set; }
        public OccupancyTracker Tracker { get; set; } = new OccupancyTracker();
    }
}
