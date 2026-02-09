using Crestron.SimplSharp;
using System;

namespace Rmc4.MqttOccupancy.Domain
{
    public sealed class OccupancyTracker
    {
        private readonly object _sync = new object();
        private ushort _current;

        public ushort Current { get { lock (_sync) return _current; } }
        public event Action<ushort> OccupancyChanged;

        public void Increment() => Set((ushort)Math.Min(ushort.MaxValue, Current + 1));
        public void Decrement() => Set((ushort)(Current == 0 ? 0 : Current - 1));
        public void Override(int value) => Set((ushort)Math.Max(0, Math.Min(ushort.MaxValue, value)));

        private void Set(ushort value)
        {
            bool changed;
            lock (_sync)
            {
                changed = (value != _current);
                _current = value;
            }
            if (changed) OccupancyChanged?.Invoke(value);
        }
    }
}