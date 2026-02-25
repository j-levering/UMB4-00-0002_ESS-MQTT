using System;
using System.Collections.Generic;
using System.Linq;

namespace Rmc4.MqttOccupancy.Domain
{
    /// <summary>
    /// Aggregates occupancy counts from multiple cameras.
    /// </summary>
    public sealed class AggregateOccupancyTracker
    {
        private readonly object _sync = new object();
        private readonly Dictionary<string, CameraOccupancyTracker> _cameras =
            new Dictionary<string, CameraOccupancyTracker>(StringComparer.Ordinal);

        public ushort Total
        {
            get
            {
                lock (_sync)
                {
                    var sum = _cameras.Values.Sum(c => (long)c.Current);
                    return (ushort)Math.Min(ushort.MaxValue, sum);
                }
            }
        }

        public IReadOnlyDictionary<string, ushort> CameraCounts
        {
            get
            {
                lock (_sync)
                {
                    return _cameras.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.Current);
                }
            }
        }

        public event Action<ushort> TotalChanged;
        public event Action<string, ushort> CameraOccupancyChanged;

        public CameraOccupancyTracker RegisterCamera(string cameraId, ushort maxThreshold = 100)
        {
            lock (_sync)
            {
                if (_cameras.ContainsKey(cameraId))
                    throw new InvalidOperationException($"Camera '{cameraId}' already registered");

                var camera = new CameraOccupancyTracker(cameraId, maxThreshold);
                camera.OccupancyChanged += (id, count) =>
                {
                    CameraOccupancyChanged?.Invoke(id, count);
                    TotalChanged?.Invoke(Total);
                };

                _cameras.Add(cameraId, camera);
                return camera;
            }
        }

        public CameraOccupancyTracker GetCamera(string cameraId)
        {
            lock (_sync)
            {
                if (!_cameras.TryGetValue(cameraId, out var camera))
                    throw new KeyNotFoundException($"Camera '{cameraId}' not found");
                return camera;
            }
        }

        public bool TryGetCamera(string cameraId, out CameraOccupancyTracker camera)
        {
            lock (_sync)
            {
                return _cameras.TryGetValue(cameraId, out camera);
            }
        }
    }
}