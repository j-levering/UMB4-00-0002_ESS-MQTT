using System;
using System.Collections.Generic;
using System.Linq;

namespace Rmc4.MqttOccupancy.Domain
{
    public sealed class ZoneManager
    {
        private readonly object _sync = new object();
        private readonly Dictionary<string, Zone> _zones = new Dictionary<string, Zone>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, HashSet<string>> _cameraToZones = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        public void CreateZone(string zoneId)
        {
            lock (_sync)
            {
                if (!_zones.ContainsKey(zoneId))
                {
                    _zones[zoneId] = new Zone { ZoneId = zoneId };
                }
            }
        }

        public Zone GetZone(string zoneId)
        {
            lock (_sync)
            {
                return _zones.TryGetValue(zoneId, out var zone) ? zone : null;
            }
        }

        public IEnumerable<Zone> GetAllZones()
        {
            lock (_sync)
            {
                return _zones.Values.ToList();
            }
        }

        public void AddCameraToZone(string cameraId, string zoneId)
        {
            lock (_sync)
            {
                CreateZone(zoneId);

                if (!_cameraToZones.ContainsKey(cameraId))
                {
                    _cameraToZones[cameraId] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                }

                _cameraToZones[cameraId].Add(zoneId);
            }
        }

        public void RemoveCameraFromZone(string cameraId, string zoneId)
        {
            lock (_sync)
            {
                if (_cameraToZones.TryGetValue(cameraId, out var zones))
                {
                    zones.Remove(zoneId);
                }
            }
        }

        public IEnumerable<string> GetZonesForCamera(string cameraId)
        {
            lock (_sync)
            {
                if (_cameraToZones.TryGetValue(cameraId, out var zones))
                {
                    return zones.ToList();
                }
                return Enumerable.Empty<string>();
            }
        }

        public IEnumerable<string> GetCamerasForZone(string zoneId)
        {
            lock (_sync)
            {
                var cameras = new List<string>();
                foreach (var kvp in _cameraToZones)
                {
                    if (kvp.Value.Contains(zoneId))
                    {
                        cameras.Add(kvp.Key);
                    }
                }
                return cameras;
            }
        }
    }
}
