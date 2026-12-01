using LiteMonitor.src.SystemServices;

static void Expect(bool condition, string name)
{
    if (!condition) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name);
}

var a = new GpuEngineAggregation();
var target = new GpuLuid(0, 0xD3A0);
const string e0 = "pid_123_luid_0x00000000_0x0000D3A0_phys_0_eng_0_engtype_3D";
const string e1 = "pid_456_luid_0x00000000_0x0000D3A0_phys_0_eng_0_engtype_3D";
const string copy = "pid_456_luid_0x00000000_0x0000D3A0_phys_0_eng_1_engtype_Copy";
const string other = "pid_789_luid_0x00000000_0x0000D3A1_phys_0_eng_0_engtype_3D";
a.Begin(target);
a.Add(e0, 40, true); a.Add(e1, 35, true); a.Add(copy, 25, true); a.Add(other, 100, true);
Expect(a.Result() == 75, "sum per engine then max; isolate other adapters");
a.Begin(target); a.Add(e0, 0, true); Expect(a.Result() == 0, "zero is valid");
a.Begin(target); a.Add(e0, 99, false); a.Add(e1, double.NaN, true); a.Add(other, 100, true);
Expect(a.Result() == null, "invalid or missing selected-adapter data");
a.Begin(target); a.Add(e0, 70, true); a.Add(e1, 50, true);
Expect(a.Result() == 100, "clamp");
a.Begin(target); a.Add(e0, 20, true); a.Add(e1.Replace("phys_0", "phys_1"), 90, true);
Expect(a.Result() == null, "ambiguous linked physical adapters");
Expect(!GpuEngineAggregation.TryParse("broken", out _, out _, out _), "malformed name");
Expect(GpuEngineAggregation.TryParse(e0.Replace("0x00000000", "0xFFFFFFFF"), out var luid, out _, out _) &&
    luid.High == uint.MaxValue && luid.Low == 0xD3A0, "unsigned LUID halves");
const string arc = @"\\?\PCI#VEN_8086&DEV_E20B&SUBSYS_12345678#4&123&0&0008#{1ca05180-a699-450a-9a0c-de4fbe3ddd89}";
Expect(GpuEngineAggregation.MatchesDevice("0xE20B", arc, true), "Intel PCI model match");
Expect(!GpuEngineAggregation.MatchesDevice("0xE20A", arc, true), "different PCI device");
Expect(GpuEngineAggregation.MatchesDevice(@"PCI\VEN_8086&DEV_E20B&SUBSYS_12345678\4&123&0&0008", arc, true), "exact PnP match");
Expect(!GpuEngineAggregation.MatchesDevice(@"PCI\VEN_8086&DEV_E20B&SUBSYS_12345678\4&123&0&0009", arc, true), "different physical instance");
Console.WriteLine("GPU load aggregation tests passed.");
