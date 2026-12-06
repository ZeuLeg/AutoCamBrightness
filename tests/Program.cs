using AutoCamBrightness;

var physical = new CameraCandidate(1, "USB2.0 HD UVC WebCam", true, "USB");
var droid = new CameraCandidate(0, "DroidCam Video", true, "ROOT");
var virtualUnknownName = new CameraCandidate(2, "Video Source", true, "SWD");
var ir = new CameraCandidate(3, "Integrated IR Camera", true, "USB");
var integrated = new CameraCandidate(4, "Integrated RGB Camera", true, "ACPI");
var external = new CameraCandidate(5, "External Webcam", true, "USB");
var unknown = new CameraCandidate(6, "Camera Without PnP Info", true, null);
var software = new CameraCandidate(7, "Software Source", false, "USB");
var knownVirtualOnUsb = new CameraCandidate(8, "DroidCam Video", true, "USB");
var missingHw = new CameraCandidate(9, "Physical Without MF Flag", null, "USB");
var duplicate = new CameraCandidate(10, physical.Name, true, "USB");

int passed = 0, failed = 0;
void Check(string name, CameraCandidate[] cameras, string? filter, CameraSelectionStatus status, int? index = null)
{
    var result = CameraSelection.Select(cameras, filter);
    if (result.Status == status && result.Camera?.Index == index)
    {
        Console.WriteLine($"PASS {name}");
        passed++;
    }
    else
    {
        Console.Error.WriteLine($"FAIL {name}: expected {status}/{index}, got {result.Status}/{result.Camera?.Index}");
        failed++;
    }
}

Check("DroidCam regression: same MF hardware flag, physical wins", [droid, physical], "", CameraSelectionStatus.Selected, 1);
Check("Physical wins regardless of enumeration order", [physical, droid], "", CameraSelectionStatus.Selected, 1);
Check("Unknown virtual name on SWD rejected", [virtualUnknownName, physical], null, CameraSelectionStatus.Selected, 1);
Check("IR device excluded even on physical bus", [ir, physical], "", CameraSelectionStatus.Selected, 1);
Check("Unique integrated device preferred", [external, integrated], "", CameraSelectionStatus.Selected, 4);
Check("Multiple indistinguishable physical devices require explicit selection", [physical, external], "", CameraSelectionStatus.MultipleAutomaticCameras);
Check("Virtual-only never silently selected", [droid, virtualUnknownName], "", CameraSelectionStatus.NoSafeAutomaticCamera);
Check("IR-only never silently selected", [ir], "", CameraSelectionStatus.NoSafeAutomaticCamera);
Check("Missing PnP information fails closed", [unknown], "", CameraSelectionStatus.NoSafeAutomaticCamera);
Check("Explicit software metadata excluded", [software], "", CameraSelectionStatus.NoSafeAutomaticCamera);
Check("Known virtual name excluded even with USB", [knownVirtualOnUsb], "", CameraSelectionStatus.NoSafeAutomaticCamera);
Check("Physical PnP evidence suffices when MF flag missing", [missingHw], "", CameraSelectionStatus.Selected, 9);
Check("Explicit selection can override automatic policy", [droid, physical], "DroidCam Video", CameraSelectionStatus.Selected, 0);
Check("Explicit name exact match preferred over substring", [physical, physical with { Index = 11, Name = physical.Name + " Plus" }], physical.Name, CameraSelectionStatus.Selected, 1);
Check("Unique partial filter is case insensitive", [droid, physical], "uvc", CameraSelectionStatus.Selected, 1);
Check("Ambiguous substring rejected", [physical, external], "webcam", CameraSelectionStatus.AmbiguousFilter);
Check("Duplicate exact name rejected", [physical, duplicate], physical.Name, CameraSelectionStatus.AmbiguousFilter);
Check("Missing explicit selection never falls back", [physical], "Missing Camera", CameraSelectionStatus.FilterNotFound);
Check("Empty device list", [], "", CameraSelectionStatus.NoSafeAutomaticCamera);
Check("Whitespace auto filter", [physical], "  ", CameraSelectionStatus.Selected, 1);

Console.WriteLine($"Camera selection regression suite: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
