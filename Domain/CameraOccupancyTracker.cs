using System;

namespace Rmc4.MqttOccupancy.Domain
{
    /// <summary>
    /// Tracks occupancy for a single camera with configurable thresholds.
    /// </summary>
    public sealed class CameraOccupancyTracker
    {
        private readonly object _sync = new object();
        private ushort _current;
        private readonly string _cameraId;
        private readonly ushort _maxThreshold;

        public string CameraId => _cameraId;
        public ushort Current { get { lock (_sync) return _current; } }
        public ushort MaxThreshold => _maxThreshold;
        public event Action<string, ushort> OccupancyChanged;  // (cameraId, count)

        public CameraOccupancyTracker(string cameraId, ushort maxThreshold = 100)
        {
            _cameraId = cameraId ?? throw new ArgumentNullException(nameof(cameraId));
            _maxThreshold = maxThreshold;
        }

        public void Increment() => Set((ushort)Math.Min(_maxThreshold, Current + 1));
        public void Decrement() => Set((ushort)(Current == 0 ? 0 : Current - 1));
        public void Override(int value) => Set((ushort)Math.Max(0, Math.Min(_maxThreshold, value)));

        private void Set(ushort value)
        {
            bool changed;
            lock (_sync)
            {
                changed = (value != _current);
                _current = value;
            }
            if (changed) OccupancyChanged?.Invoke(_cameraId, value);
        }
    }
}