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

trailer.jsonKey = "SAMTrailer1";
trailer.unitName = "StratoLance R9 Launcher";
trailer.height = 7.9f;
var truck = (VehicleDefinition)RuntimeHelpers.GetUninitializedObject(typeof(VehicleDefinition));
truck.jsonKey = "Truck2-RSAM";
truck.unitName = "MSV R9 Stratolance Launcher";
truck.mass = 18000f;
truck.width = 2.7f;
truck.length = 10.1f;
truck.height = 3.4f;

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
    Check(canFit(stockLimits, 0f, truck), key + " stock bay fits the MSV R9");
    foreach (var (name, vehicleHeight) in new[] { ("HLT-CRAM", 5f), ("HLT-HEL", 7.9f), ("StratoLance R9 Launcher", 7.9f) })
    {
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

// Each attempt starts after the VL-49 ramp has fully closed again.
var parked = (Aircraft)RuntimeHelpers.GetUninitializedObject(typeof(Aircraft));
parked.weaponStations = new();
var parkedDefinition = (AircraftDefinition)RuntimeHelpers.GetUninitializedObject(typeof(AircraftDefinition));
((Unit)parked).definition = parkedDefinition;
parkedDefinition.jsonKey = "QuadVTOL1";
var station = new WeaponStation(parked, true, false, false, false);
var bayCargo = (UnitCargo)RuntimeHelpers.GetUninitializedObject(typeof(UnitCargo));
bayCargo.ammo = 1;
station.Weapons.Add(bayCargo);
var closed = new TestRamp { Closed = true };
var release = new CargoDeployment(closed);
for (int press = 1; press <= 2; press++)
{
    bool queued = release.TryQueueGroundDrop(parked, bayCargo, station, server: true, authority: false);
    Check(queued && closed.Requests == press, "Closed ramp consumed release press " + press);
    closed.Closed = false;
    Check(!release.TryQueueGroundDrop(parked, bayCargo, station, true, true), "Open ramp uses native release");
    Check(bayCargo.ammo == 1, "Only the game may debit cargo");
    closed.Closed = true;
}

Check(!release.TryQueueGroundDrop(parked, bayCargo, station, false, false), "No remote authority");
station.Number = 3;
station.Weapons.Insert(0, null);
Check(release.TryQueueGroundDrop(parked, bayCargo, station, false, true) && closed.Sent == (3, 1),
    "Pilot requests the correct server station and bay");
parked.speed = 2.5f;
Check(release.TryQueueGroundDrop(parked, bayCargo, station, false, true), "Rolling on the runway still queues a drop");
parked.radarAlt = 5f;
Check(release.TryQueueGroundDrop(parked, bayCargo, station, false, true), "Last ground height queues a drop");
parked.speed = 0f;
parked.radarAlt = 5.01f;
Check(!release.TryQueueGroundDrop(parked, bayCargo, station, true, true), "Airdrop keeps native door behavior");
parked.radarAlt = 0f;
bayCargo.ammo = 0;
Check(!release.TryQueueGroundDrop(parked, bayCargo, station, true, true) && closed.Requests == 2, "No empty drops");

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
// The carried model is already absent from the ammo count when the native ground roll begins.
parked.weaponStations.Add(station);
bayCargo.SetLimits(default, null);
bayCargo.GetCargoDefinitions().Add(truck);
Check(ReferenceEquals(GroundRoll.SingleLoad(parked), bayCargo), "Single vehicle follows the centreline");
station.Weapons.Add(cargo);
Check(GroundRoll.SingleLoad(parked) is null, "Split bays retain unloading spread");
station.Weapons.RemoveAt(station.Weapons.Count - 1);
bayCargo.GetCargoDefinitions().Add(trailer);
Check(GroundRoll.SingleLoad(parked) is null, "Last vehicle in a convoy retains spread");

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

var chimeraTrailer = (VehicleDefinition)RuntimeHelpers.GetUninitializedObject(typeof(VehicleDefinition));
chimeraTrailer.jsonKey = "Aryx_MC260_R9SAMLauncher";
chimeraTrailer.unitName = "R9 Stratolance SAM Launcher";
var launchers = new List<UnitDefinition> { trailer, truck, chimeraTrailer };
CargoPolicy.FilterVehicles(launchers, CargoPolicy.ParseDenylist("hypersonic,ballistic,nuclear"), "HLT");
Check(launchers.Count == 2 && ReferenceEquals(launchers[0], truck) && ReferenceEquals(launchers[1], chimeraTrailer),
    "Offer the MSV and Chimera R9 launchers together");
CargoPolicy.FilterVehicles(launchers, CargoPolicy.ParseDenylist(" , mSv,  ,radar ,"), "HLT");
Check(launchers.Count == 1 && ReferenceEquals(launchers[0], chimeraTrailer), "Allow the Chimera R9 without the MSV");
var stockLaunchers = new List<UnitDefinition> { trailer, truck };
CargoPolicy.FilterVehicles(stockLaunchers, Array.Empty<string>(), "HLT");
Check(stockLaunchers.Count == 1 && ReferenceEquals(stockLaunchers[0], truck), "MSV R9 without the Chimera mod");

var hlt = (VehicleDefinition)RuntimeHelpers.GetUninitializedObject(typeof(VehicleDefinition));
hlt.jsonKey = "LaserTrailer1";
hlt.unitName = "HLT-HEL";
var msv = (VehicleDefinition)RuntimeHelpers.GetUninitializedObject(typeof(VehicleDefinition));
msv.jsonKey = "Truck2-FC";
msv.unitName = "MSV Fire Control";
var mobileCram = (VehicleDefinition)RuntimeHelpers.GetUninitializedObject(typeof(VehicleDefinition));
mobileCram.jsonKey = "Truck2-CRAM";
mobileCram.unitName = "MSV CRAM";
var fixedCram = (VehicleDefinition)RuntimeHelpers.GetUninitializedObject(typeof(VehicleDefinition));
fixedCram.jsonKey = "CRAMTrailer1";
fixedCram.unitName = "HLT-CRAM";
foreach (var family in new[] { "HLT", "MSV", "Both" })
{
    var vehicles = new List<UnitDefinition> { hlt, msv, truck, trailer, chimeraTrailer, fixedCram, mobileCram };
    CargoPolicy.FilterVehicles(vehicles, Array.Empty<string>(), family);
    bool Has(UnitDefinition unit) => vehicles.Any(v => ReferenceEquals(v, unit));
    Check(Has(hlt) == (family != "MSV") && Has(msv) == (family != "HLT"), family + " logistics filter");
    Check(Has(fixedCram) == (family != "MSV") && Has(mobileCram) == (family != "HLT"), family + " CRAM filter");
    Check(Has(truck) && Has(chimeraTrailer) && !Has(trailer), family + " R9 options");
}
var choices = new List<UnitDefinition> { hlt, msv, truck, trailer };
CargoPolicy.FilterVehicles(choices, Array.Empty<string>(), "Both");
Check(choices.Count == 3 && ReferenceEquals(choices[0], hlt) && ReferenceEquals(choices[1], msv)
    && ReferenceEquals(choices[2], truck), "Both vehicle families remain available");
CargoPolicy.FilterVehicles(choices, CargoPolicy.ParseDenylist("hLt, R9"), "Both");
Check(choices.Count == 1 && ReferenceEquals(choices[0], msv), "Case-insensitive name filters");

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
chimeraTrailer.mass = 20000f;
chimeraTrailer.width = 2.8f;
chimeraTrailer.length = 5.8f;
chimeraTrailer.height = 3f;
var floor = new RectPacker(expanded.dimensions.x, expanded.dimensions.z);
Check(canFit(expanded, 0, truck) && floor.Insert(truck.width, truck.length).HasValue
    && canFit(expanded, truck.mass, chimeraTrailer) && floor.Insert(chimeraTrailer.width, chimeraTrailer.length).HasValue,
    "Chimera can carry both R9 variants together");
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
PricingTests.Run();
CargoLogTests.Run();
RampTests.Run();
DeploymentDiagnosticsTests.Run(parked);
Console.WriteLine("Cargo logging, inventory, policy, deployment, pricing and Blueprinter lifecycle checks passed.");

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
    public bool Moving = true;
    public bool Closed;
    public bool Loaded = true;
    public int Requests;

    public (byte station, byte bay) Sent;
    public bool WaitingForRamp(UnitCargo cargo) => Closed;
    public void SendDrop(Aircraft aircraft, UnitCargo cargo, byte station, byte bay) => Sent = (station, bay);
    public bool IsMoving(CarriedUnit model) => Moving;
    public bool Exists(UnitCargo cargo) => Loaded;
    public void RequestDrop(UnitCargo cargo) => Requests++;
}
