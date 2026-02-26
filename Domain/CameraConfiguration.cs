namespace Rmc4.MqttOccupancy.Domain
{
    public sealed class CameraConfiguration
    {
        public string CameraId { get; set; }
        public string MacAddress { get; set; }
        public ushort MaxThreshold { get; set; } = 100;
        public string IncrementTopic { get; set; }
        public string DecrementTopic { get; set; }
    }
}