# Zone UI Integration Implementation

## Summary of Changes

This implementation connects zone occupancy tracking to the UI layer, enabling real-time UI updates for each zone.

## Changes Made

### 1. Zone.cs - Added JoinIndex Property

**File**: `Domain/Zone.cs`

Added a `JoinIndex` property to map zones to Crestron UI join indices:

```csharp
public sealed class Zone
{
    public string ZoneId { get; set; }
    public uint JoinIndex { get; set; }
    public OccupancyTracker Tracker { get; set; } = new OccupancyTracker();
}
```

The `JoinIndex` is a Crestron concept where each UI control element is mapped to a numeric join index for bidirectional communication between the control system and the UI panel.

### 2. UiBinding.cs - Zone-Aware UI Updates

**File**: `Ui/UiBinding.cs`

Enhanced UiBinding to accept and utilize ZoneManager:

```csharp
public sealed class UiBinding
{
    private readonly ZoneManager _zoneManager;

    public UiBinding(uint deviceId, CrestronControlSystem controlSystem)
        : this(deviceId, controlSystem, null)
    {
    }

    public UiBinding(uint deviceId, CrestronControlSystem controlSystem, ZoneManager zoneManager)
    {
        _ipid = deviceId;
        _controlSystem = controlSystem;
        _zoneManager = zoneManager;
    }

    public void UpdateZoneOccupancy(string zoneId, ushort value)
    {
        if (_panel == null || _zoneManager == null) return;

        var zone = _zoneManager.GetZone(zoneId);
        if (zone == null || zone.JoinIndex == 0) return;

        _panel.UShortInput[zone.JoinIndex].UShortValue = value;
        _panel.StringInput[zone.JoinIndex].StringValue = value.ToString();
    }
}
```

- Overloaded constructor allows backward compatibility (ZoneManager optional)
- New `UpdateZoneOccupancy()` method sends zone occupancy updates to the UI via the zone's join index

### 3. ControlSystem.cs - Zone Initialization and Event Subscriptions

**File**: `ControlSystem.cs`

#### Zone Creation with Join Indices

```csharp
_zoneManager.CreateZone("Building");
_zoneManager.GetZone("Building").JoinIndex = 2;

_zoneManager.CreateZone("Floor1");
_zoneManager.GetZone("Floor1").JoinIndex = 3;

_zoneManager.CreateZone("Floor2");
_zoneManager.GetZone("Floor2").JoinIndex = 4;
```

Each zone is assigned a unique join index (join 1 is reserved for legacy occupancy).

#### UI Binding with ZoneManager

```csharp
_ui = new Ui.UiBinding(deviceId: 0x03, this, _zoneManager);
_ui.Initialize();
```

#### Zone Occupancy Event Subscriptions

```csharp
foreach (var zone in _zoneManager.GetAllZones())
{
    var capturedZoneId = zone.ZoneId;
    zone.Tracker.OccupancyChanged += value =>
    {
        CrestronConsole.PrintLine($"[Occupancy] Zone '{capturedZoneId}': {value}");
        _ui?.UpdateZoneOccupancy(capturedZoneId, value);
    };
}
```

This subscribes to each zone's `OccupancyChanged` event. When a zone's occupancy changes (from MQTT events or console commands), the UI is automatically updated.

## Data Flow

### When an MQTT Event Arrives

1. **MqttService.OnMessageAsync()** receives MQTT message
2. **Zone occupancy incremented/decremented** via `zone.Tracker.Increment()`
3. **OccupancyChanged event fires** on the zone's tracker
4. **ControlSystem event handler** catches the event
5. **UI.UpdateZoneOccupancy()** is called with zone ID and new count
6. **UI panel receives analog and string updates** via the join index
7. **UI displays updated occupancy** for that zone

### When Console Command Updates Zone

1. User runs: `mqtt zones Floor1 count set 5`
2. **ControlSystem.MqttZones()** calls `zone.Tracker.Override(5)`
3. **OccupancyChanged event fires**
4. **Same flow as above** → UI updates

## Join Index Mapping

| Join Index | Purpose |
|-----------|---------|
| 1 | Legacy area occupancy (backward compatibility) |
| 2 | Building zone occupancy |
| 3 | Floor1 zone occupancy |
| 4 | Floor2 zone occupancy |

## UI Integration Points

### Analog Joins
Send numeric occupancy counts:
```csharp
_panel.UShortInput[zone.JoinIndex].UShortValue = value;
```

### String Joins  
Send text representation of counts:
```csharp
_panel.StringInput[zone.JoinIndex].StringValue = value.ToString();
```

## Key Features

✅ **Automatic UI Updates** - Zone changes trigger UI updates via event subscriptions  
✅ **Per-Zone Tracking** - Each zone independently updates its UI elements  
✅ **Multiple Zones** - UI can display Building, Floor1, Floor2, etc. simultaneously  
✅ **Event-Driven** - Changes from MQTT or console commands both trigger UI updates  
✅ **Extensible** - Easy to add more zones by assigning new join indices  
✅ **Thread-Safe** - OccupancyTracker events are thread-safe  

## Console Commands to Test

```bash
# View current zone counts
mqtt zones list

# Set a zone count manually
mqtt zones Building count set 5
mqtt zones Floor1 count set 3

# Add/remove cameras
mqtt zones Floor2 add ESMS-Entrance
mqtt zones Floor2 remove ESMS-Entrance
```

All of these will trigger `OccupancyChanged` events and update the UI in real-time.

## Next Steps

When implementing JSON configuration, the zone join indices would be read from the config file:

```json
{
  "zones": [
    {
      "zoneId": "Building",
      "joinIndex": 2,
      "cameras": ["ESMS-Entrance", "ESMS-Rear", "IDF-Entrance"]
    },
    {
      "zoneId": "Floor1",
      "joinIndex": 3,
      "cameras": ["ESMS-Entrance", "ESMS-Rear"]
    }
  ]
}
```
