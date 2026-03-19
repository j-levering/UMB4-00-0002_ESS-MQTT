# Multi-Zone Occupancy Tracking Implementation

## Overview
This implementation adds multi-zone occupancy tracking capability to the MQTT occupancy system, allowing:
- Multiple independent zones (Floor1, Floor2, Building, etc.)
- Cameras to participate in multiple zones simultaneously
- Individual occupancy tracking per zone
- Dynamic zone management via console commands
- Static configuration in code
- Foundation for future JSON configuration support

## Architecture

### New Classes

#### `Zone.cs` (Domain)
```csharp
public sealed class Zone
{
    public string ZoneId { get; set; }
    public OccupancyTracker Tracker { get; set; } = new OccupancyTracker();
}
```
Represents a single zone with its own occupancy tracker.

#### `ZoneManager.cs` (Domain)
Thread-safe manager for zones and camera-to-zone mappings:
- `CreateZone(zoneId)` - Create a new zone
- `GetZone(zoneId)` - Retrieve a zone
- `GetAllZones()` - List all zones
- `AddCameraToZone(cameraId, zoneId)` - Assign camera to zone
- `RemoveCameraFromZone(cameraId, zoneId)` - Remove camera from zone
- `GetZonesForCamera(cameraId)` - Get all zones a camera belongs to
- `GetCamerasForZone(zoneId)` - Get all cameras in a zone

### Updated Classes

#### `MqttService.cs` (Services)
Enhanced to support multi-zone updates:
- New constructor overload accepting `ZoneManager` and camera mapping
- `OnMessageAsync()` updated to:
  - Update legacy single tracker (backward compatibility)
  - Retrieve all zones for the camera from the event
  - Update occupancy for each zone the camera belongs to
  - Log zone updates in debug mode

#### `ControlSystem.cs`
- Initializes `ZoneManager` in `InitializeSystem()`
- Creates example zones: Building, Floor1, Floor2
- Assigns cameras to zones statically:
  - ESMS-Entrance → Building + Floor1
  - ESMS-Rear → Building + Floor1
  - IDF-Entrance → Floor2
- Passes `ZoneManager` to `MqttService`
- Added new `MqttZones()` command handler

## Console Commands

All zone operations are accessible via the unified `mqtt` command:

### List all zones
```
mqtt zones list
```
Output example:
```
Zones:
  Building: count=5, cameras=2
  Floor1: count=3, cameras=2
  Floor2: count=2, cameras=1
```

### Get zone occupancy
```
mqtt zones <zoneid> count
```
Example:
```
mqtt zones Floor1 count
```

### Set zone occupancy
```
mqtt zones <zoneid> count set <value>
```
Example:
```
mqtt zones Floor1 count set 10
```

### List cameras in zone
```
mqtt zones <zoneid> cameras
```
Example:
```
mqtt zones Building cameras
```

### Add camera to zone
```
mqtt zones <zoneid> add <cameraid>
```
Example:
```
mqtt zones Floor2 add ESMS-Entrance
```

### Remove camera from zone
```
mqtt zones <zoneid> remove <cameraid>
```
Example:
```
mqtt zones Floor2 remove IDF-Entrance
```

## Example Usage Scenario

### Initial Setup (in InitializeSystem)
```csharp
_zoneManager.CreateZone("Building");
_zoneManager.CreateZone("Floor1");
_zoneManager.CreateZone("Floor2");

// Entrance camera feeds both ground floor and building total
_zoneManager.AddCameraToZone("ESMS-Entrance", "Building");
_zoneManager.AddCameraToZone("ESMS-Entrance", "Floor1");

// Stairwell only feeds Floor2
_zoneManager.AddCameraToZone("IDF-Entrance", "Floor2");
```

### Runtime Adjustments (via console)
```
// Query current state
mqtt zones list

// Temporarily move a camera
mqtt zones Floor1 remove ESMS-Entrance
mqtt zones Floor2 add ESMS-Entrance

// Manually set count (e.g., after emergency reset)
mqtt zones Building count set 0
mqtt zones Floor1 count set 0
```

## Data Flow

1. **MQTT Event Received** (MqttService.OnMessageAsync)
2. **Parse Event** → Camera ID extracted from topic mapping
3. **Lookup Zones** → Query ZoneManager for all zones containing this camera
4. **Update All Zones** → For each zone:
   - Call `zone.Tracker.Increment()` or `Decrement()`
   - Trigger `OccupancyChanged` event on that zone's tracker
5. **Legacy Update** → Also update primary `_tracker` for backward compatibility
6. **Logging** → Console output for debug visibility

## Thread Safety

- `ZoneManager` uses internal locking for thread-safe access
- Zone trackers (`OccupancyTracker`) are inherently thread-safe
- All camera-to-zone mappings are protected by `ZoneManager` locks

## Backward Compatibility

- Original single `OccupancyTracker` (_tracker) continues to work
- Existing code using `_tracker` is unaffected
- New zones are optional - system works with zones or without

## Future Enhancements

### JSON Configuration (Next Phase)
Properties loading priority:
1. Hard-coded defaults in code
2. JSON config file (if exists on processor)
3. Console command overrides

Example JSON structure:
```json
{
  "zones": [
    {
      "zoneId": "Building",
      "cameras": ["ESMS-Entrance", "ESMS-Rear", "IDF-Entrance"]
    },
    {
      "zoneId": "Floor1",
      "cameras": ["ESMS-Entrance", "ESMS-Rear"]
    }
  ]
}
```

### Additional Features
- Zone hierarchy/nesting
- Zone-specific MQTT publishing
- Per-zone threshold alerts
- Zone state persistence
