using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NuclearOption.SavedMission;
using Simcity;
using UnityEngine;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

// Invoke the installed game's numeric fit check without starting Unity.
var canFit = typeof(CargoManagerUI).GetMethod("CanFit", BindingFlags.Static | BindingFlags.NonPublic)
    .CreateDelegate<Func<CargoLimits, float, UnitDefinition, bool>>();
var trailer = (VehicleDefinition)RuntimeHelpers.GetUninitializedObject(typeof(VehicleDefinition));
trailer.mass = 18000f;
trailer.width = 2.8f;
trailer.length = 10.5f;

// Escalation starts both factions without HLT-HEL inventory.
var state = typeof(GameManager).GetProperty(nameof(GameManager.gameState));
var originalState = GameManager.gameState;
var hq = (FactionHQ)RuntimeHelpers.GetUninitializedObject(typeof(FactionHQ));
var savedCargo = new CargoLoad(new List<string> { "LaserTrailer1" });
try
{
    foreach (var mode in new[] { GameState.SinglePlayer, GameState.Multiplayer, GameState.Editor })
    {
        state.SetValue(null, mode);
        foreach (var missionSetting in new[] { false, true })
        {
            var ignoreStock = missionSetting;
            CargoPolicy.IgnoreCargoSupply(ref ignoreStock);
            Check(ignoreStock == (mode != GameState.Editor || missionSetting), mode + " cargo inventory");
            if (mode == GameState.Editor) continue;
            hq.ignoreCargoSupply = ignoreStock;
            Check(savedCargo.AvailableFromHQ(hq, new()), mode + " saved HLT-HEL loadout without stock");
        }
    }
}
finally
{
    state.SetValue(null, originalState);
}

// Dimensions and definition masses from 0.35.2, in meters and kilograms.
foreach (var jet in new[] { false, true })
{
    var key = jet ? "CargoJet1" : "QuadVTOL1";
    float width = jet ? 7f : 3.5f, length = jet ? 20.5f : 12f, height = jet ? 4.5f : 4f;
    float mass = jet ? 130000f : 20000f;
    var stockLimits = new CargoLimits(new Vector3(width, height, length), mass);
    Check(CargoPolicy.Supports(key), key);
    var limits = CargoPolicy.ExpandBay(key, "Cargo Bay", stockLimits);
    Check(limits.massLimit == (jet ? 130000f : 24000f), key + " capacity");
    Check(limits.dimensions.x == width && limits.dimensions.z == length, key + " floor");
    foreach (var (name, vehicleHeight) in new[] { ("HLT-CRAM", 5f), ("HLT-HEL", 7.9f), ("StratoLance R9 Launcher", 7.9f) })
    {
        Check(CargoPolicy.ShowVehicle("", name, "HLT", new[] { "hypersonic", "ballistic", "nuclear" }), name);
        trailer.height = vehicleHeight;
        Check(!canFit(stockLimits, 0f, trailer), key + " stock " + name);
        Check(canFit(limits, 0f, trailer), key + " " + name);
        Check(canFit(limits, trailer.mass, trailer) == jet, key + " second trailer mass");
    }
}

foreach (var (key, bay, stock, expected) in new[] {
    ("QuadVTOL1", "Cargo Bay(Rear)", 10000f, 12000f),
    ("UtilityHelo1", "Cargo Bay (Front)", 3500f, 4000f),
    ("UtilityHelo1", "Cargo Bay", 6500f, 8000f),
    ("Aryx_CargoPlane1", "Mission Bay", 50000f, 90000f),
    ("Aryx_CargoPlane1", "Cargo Bay (Rear)", 30000f, 45000f),
    ("QuadVTOL1", "Cargo Bay", 30000f, 30000f),
    ("Unknown", "Cargo Bay", 2000f, 2000f)
})
{
    var original = new CargoLimits(new Vector3(1.9f, 1.8f, 5.5f), stock);
    var limits = CargoPolicy.ExpandBay(key, bay, original);
    Check(limits.Equals(CargoPolicy.ExpandBay(key, bay, limits)), key + " repeated registration");
    Check(limits.massLimit == expected, key + " " + bay);
    if (key == "UtilityHelo1" && bay == "Cargo Bay")
        Check(limits.dimensions.x >= 2.4f && limits.dimensions.y >= 2.6f, "Ibis LCV25 AA");
    if (key == "Unknown" || bay.Contains("Front") || key == "QuadVTOL1" && bay.Contains("Rear"))
        Check(limits.dimensions.Equals(original.dimensions), "Unexpected resize " + key);
}

var manifest = Enumerable.Range(0, 16).Select(i =>
{
    var unit = (VehicleDefinition)RuntimeHelpers.GetUninitializedObject(typeof(VehicleDefinition));
    unit.jsonKey = i % 2 == 0 ? "UGV1_grenade" : "UGV1_SAM";
    return unit;
}).ToArray();
// Use the installed game's cargo storage and ammo counters without starting a Unity scene.
var aircraft = (Aircraft)RuntimeHelpers.GetUninitializedObject(typeof(Aircraft));
var definition = (AircraftDefinition)RuntimeHelpers.GetUninitializedObject(typeof(AircraftDefinition));
((Unit)aircraft).definition = definition;
definition.jsonKey = "Aryx_CargoPlane1";
var cargo = (UnitCargo)RuntimeHelpers.GetUninitializedObject(typeof(UnitCargo));
cargo.SetLimits(default, null);
cargo.GetCargoDefinitions().AddRange(manifest);
cargo.ammo = manifest.Length - 1;
var deploying = (CarriedUnit)RuntimeHelpers.GetUninitializedObject(typeof(CarriedUnit));
var scene = new TestRamp();
var drops = new CargoDeployment(scene);
var next = drops.BeginDrop(aircraft, cargo, deploying);
Check(next != null && next.MoveNext() && next.Current is WaitForSeconds, "Server schedules a burst");
Check(next.MoveNext() && scene.Requests == 0, "Wait for ramp clearance");
scene.Moving = false;
Check(!next.MoveNext() && scene.Requests == 1, "Request exactly one follow-up drop");

next = drops.BeginDrop(aircraft, cargo, deploying);
Check(next.MoveNext(), "Schedule another drop");
cargo.ammo--;
Check(!next.MoveNext() && scene.Requests == 1, "Manual drop cancels the scheduled request");
next = drops.BeginDrop(aircraft, cargo, deploying);
Check(next.MoveNext(), "Start another interval");
scene.Loaded = false;
Check(!next.MoveNext() && scene.Requests == 1, "Destroyed bay cancels pending request");
scene.Loaded = true;
cargo.ammo = 0;
Check(drops.BeginDrop(aircraft, cargo, deploying) == null, "Last Hexhound ends the burst");
cargo.ammo = manifest.Length - 1;
definition.jsonKey = "CargoJet1";
Check(drops.BeginDrop(aircraft, cargo, deploying) == null, "Mercator drops only one unit");
definition.jsonKey = "Aryx_CargoPlane1";
manifest[0].jsonKey = "UGV1_SAM";
Check(drops.BeginDrop(aircraft, cargo, deploying) == null, "Unbalanced Hexhound load");
manifest[1].jsonKey = "Other";
Check(drops.BeginDrop(aircraft, cargo, deploying) == null, "Unrelated cargo in a burst");

// Unity normally populates this field when the vehicle model is created.
var payload = typeof(CarriedUnit).GetField("definition", BindingFlags.Instance | BindingFlags.NonPublic);
payload.SetValue(deploying, trailer);
scene.Moving = true;
var second = (CarriedUnit)RuntimeHelpers.GetUninitializedObject(typeof(CarriedUnit));
payload.SetValue(second, trailer);
drops.BeginDrop(aircraft, cargo, second);
scene.SecondBay = second;
scene.Moving = false;
var other = (Aircraft)RuntimeHelpers.GetUninitializedObject(typeof(Aircraft));
var position = scene.Exit;
drops.ClearRamp(other, trailer, ref position, 3.6f, 20f);
drops.ClearRamp(aircraft, manifest[0], ref position, 3.6f, 20f);
Check(position == scene.Exit, "Ignore unrelated spawns");
drops.ClearRamp(aircraft, trailer, ref position, 3.6f, 20f);
Check(position == new Vector3(-10f, 2f, 8f), "Tall cargo moves behind the ramp on the aircraft heading");
position = scene.Exit;
drops.ClearRamp(aircraft, trailer, ref position, 3.6f, 20f);
Check(position == scene.Exit, "A matching drop can only be consumed once");
position = scene.SecondExit;
drops.ClearRamp(aircraft, trailer, ref position, 3.6f, 20f);
Check(position == scene.SecondExit - Vector3.right * 20f, "Identical cargo in another bay remains tracked");
position = scene.Exit;
drops.BeginDrop(aircraft, cargo, deploying);
drops.ClearRamp(aircraft, trailer, ref position, trailer.height, 20f);
Check(position == scene.Exit, "Exact height threshold");
drops.BeginDrop(aircraft, cargo, deploying);
drops.ClearRamp(aircraft, trailer, ref position, 3.6f, 0f);
Check(position == scene.Exit, "Disabled clearance");

var denied = CargoPolicy.ParseDenylist(" ,  hLt ,  ,radar ,");
Check(!CargoPolicy.ShowVehicle(null, "HLT-HEL", "Both", denied), "Trimmed case-insensitive denylist");
Check(CargoPolicy.ShowVehicle(null, "HLT-HEL", "Both", CargoPolicy.ParseDenylist("")), "Cleared denylist");

Check(!CargoPolicy.ShowVehicle("Truck2-FC", "Fire Control", "HLT", Array.Empty<string>()), "MSV key");
Check(!CargoPolicy.ShowVehicle("LaserTrailer1", "HLT-HEL", "MSV", Array.Empty<string>()), "HLT name");
Check(!CargoPolicy.ShowVehicle(null, "Nuclear launcher", "Both", new[] { "nuclear" }), "Denylist");
Check(CargoPolicy.ShowVehicle("Truck2-FC", "MSV Fire Control", "Both", Array.Empty<string>()), "Both");

static int PackHexhounds(CargoLimits limits)
{
    var floor = new RectPacker(limits.dimensions.x, limits.dimensions.z);
    int count = 0;
    while (floor.Insert(1.6f, 2.7f).HasValue) count++;
    return count;
}

// From the MC-260 1.2.6 WeaponManager prefab, hardpointSets[0].
var chimera = new CargoLimits(new Vector3(4.8f, 3.4f, 13f), 60000f);
var expanded = CargoPolicy.ExpandBay("Aryx_CargoPlane1", "Cargo Bay", chimera);
Check(PackHexhounds(chimera) == 12, "Stock Chimera packing");
Check(PackHexhounds(expanded) >= 16 && expanded.massLimit == 60000f, "Chimera Hexhound burst");
trailer.height = 7.9f;
Check(canFit(expanded, 0, trailer), "Chimera R9");
Check(!typeof(CargoPolicy).Assembly.GetReferencedAssemblies().Any(reference =>
    reference.Name == "com.nikkorap.blueprinter"), "Blueprinter must stay optional");
int refreshes = 0;
void Refresh() => refreshes++;
Check(BlueprinterIntegration.Subscribe(null, Refresh) == null && refreshes == 0, "Blueprinter absent");
using (BlueprinterIntegration.Subscribe(typeof(TestApi), Refresh))
{
    TestApi.SetState(TestApi.State.ApplyingOps);
    Check(refreshes == 0, "Wait for Blueprinter to finish");
    TestApi.SetState(TestApi.State.Ready);
    Check(refreshes == 1, "Refresh after load");
    TestApi.SetState(TestApi.State.Failed);
    Check(refreshes == 1, "Ignore failed load");
    TestApi.SetState(TestApi.State.Ready);
    Check(refreshes == 2, "Refresh after reload");
}
using (BlueprinterIntegration.Subscribe(typeof(TestApi), Refresh))
    Check(refreshes == 3, "Already ready at startup");
TestApi.SetState(TestApi.State.ApplyingOps);
TestApi.SetState(TestApi.State.Ready);
Check(refreshes == 3, "Remove handlers on unload");
Console.WriteLine("Cargo inventory, policy, deployment and Blueprinter lifecycle checks passed.");

/// <summary>Simulates the public loading lifecycle of Blueprinter 2.2.1.</summary>
static class TestApi
{
    public enum State { NotStarted, LoadingBundles, ApplyingPatches, ApplyingOps, Ready, Failed }
    public static State CurrentState { get; private set; }
    public static event Action<State> StateChanged;

    public static void SetState(State state)
    {
        CurrentState = state;
        StateChanged?.Invoke(state);
    }
}

/// <summary>Simulates scene state and counts server requests without a running Unity player.</summary>
sealed class TestRamp : CargoDeployment.IRamp
{
    public readonly Vector3 Exit = new(10f, 2f, 8f);
    public readonly Vector3 SecondExit = new(10f, 2f, 20f);
    public CarriedUnit SecondBay;
    public bool Moving = true;
    public bool Loaded = true;
    public int Requests;

    public bool IsMoving(CarriedUnit model) => Moving;
    public bool Exists(UnitCargo cargo) => Loaded;
    public void RequestDrop(UnitCargo cargo) => Requests++;
    public Vector3? ExitDirection(CarriedUnit model, Vector3 position) =>
        !Moving && position == (ReferenceEquals(model, SecondBay) ? SecondExit : Exit) ? Vector3.right : null;
}
