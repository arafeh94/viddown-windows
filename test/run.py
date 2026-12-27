"""Tests VidDown for Windows, away from the person at this PC. Run build.ps1 first.

    python test/run.py [--shots folder [--design windows.png]] [--real link ...]

Everything happens in a temporary folder. Windows open on a desktop of their own, which nobody sees and which has neither mouse nor keyboard; the test of the window has its own
clipboard too. The installed VidDown and its data are not touched. --real downloads from the real sites and deletes the files again.
"""
import argparse, ctypes, os, shutil, subprocess, sys, tempfile
from pathlib import Path
sys.stdout.reconfigure(encoding="utf-8")
o = argparse.ArgumentParser(); o.add_argument("--shots", type=Path); o.add_argument("--design", type=Path); o.add_argument("--real", nargs="+"); o = o.parse_args()
HERE = Path(__file__).resolve().parent; APP = HERE.parent / "dist/VidDown"; FW = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319"
work = Path(tempfile.mkdtemp(prefix="viddown-test-")); code = 1

def apart(args, seconds, station=True):
    """Runs a program on a window station of its own, or only on a desktop of its own: there windows really open, but the clipboard is the usual one."""
    from ctypes import wintypes as w
    u, k = ctypes.WinDLL("user32", use_last_error=True), ctypes.WinDLL("kernel32", use_last_error=True)
    class Startup(ctypes.Structure): _fields_ = [("cb", w.DWORD), ("r", w.LPWSTR), ("desktop", w.LPWSTR), ("title", w.LPWSTR), *[(f"n{i}", w.DWORD) for i in range(8)], ("show", w.WORD), ("cb2", w.WORD), ("r2", w.LPVOID), ("i", w.HANDLE), ("o", w.HANDLE), ("e", w.HANDLE)]
    class Process(ctypes.Structure): _fields_ = [("process", w.HANDLE), ("thread", w.HANDLE), ("pid", w.DWORD), ("tid", w.DWORD)]
    for f in (u.CreateWindowStationW, u.GetProcessWindowStation, u.CreateDesktopW): f.restype = w.HANDLE
    u.CreateWindowStationW.argtypes = [w.LPCWSTR, w.DWORD, w.DWORD, w.LPVOID]; u.SetProcessWindowStation.argtypes = [w.HANDLE]; u.CreateDesktopW.argtypes = [w.LPCWSTR, w.LPVOID, w.LPVOID, w.DWORD, w.DWORD, w.LPVOID]
    u.GetUserObjectInformationW.argtypes = [w.HANDLE, ctypes.c_int, w.LPVOID, w.DWORD, w.LPVOID]
    def ok(x): return x or (_ for _ in ()).throw(ctypes.WinError(ctypes.get_last_error()))
    here = u.GetProcessWindowStation(); there = ok(u.CreateWindowStationW(None, 0, 0x37F, None)) if station else here; name = ctypes.create_unicode_buffer(200); ok(u.GetUserObjectInformationW(there, 2, name, 400, None)); own = f"viddown-test-{os.getpid()}"
    if station: ok(u.SetProcessWindowStation(there))
    try: desktop = ok(u.CreateDesktopW(own, None, None, 0, 0x1FF, None))
    finally: station and u.SetProcessWindowStation(here)
    s = Startup(desktop=name.value + "\\" + own); s.cb = ctypes.sizeof(s); p = Process(); ok(k.CreateProcessW(None, ctypes.create_unicode_buffer(subprocess.list2cmdline(map(str, args))), None, None, False, 0x08000000, None, None, ctypes.byref(s), ctypes.byref(p)))
    if k.WaitForSingleObject(w.HANDLE(p.process), seconds * 1000): k.TerminateProcess(w.HANDLE(p.process), 1); print("Took too long")
    done = w.DWORD(); k.GetExitCodeProcess(w.HANDLE(p.process), ctypes.byref(done)); return done.value

try:
    shutil.copy(APP / "VidDown.exe", work); out = work / "out.txt"
    refs = [f"-r:{FW}/WPF/{x}.dll" for x in ("PresentationCore", "PresentationFramework", "WindowsBase", "UIAutomationProvider", "UIAutomationTypes")] + [f"-r:{FW}/System.Xaml.dll", f"-r:{work}/VidDown.exe"]
    subprocess.run([FW / "csc.exe", "-nologo", "-codepage:65001", "-langversion:5", f"-out:{work}/test.exe", *refs, HERE / "Test.cs"], check=True)
    if o.shots: o.shots.mkdir(parents=True, exist_ok=True)
    runs = [["real", work, out, APP / "engine", *o.real]] if o.real else [["unit", work, out], ["start", work, out, APP / "VidDown.exe"], ["ui", work, out, *([o.shots.resolve()] if o.shots else []), *([o.design.resolve()] if o.shots and o.design else [])]]
    code = max(apart([work / "test.exe", *r], 900 if o.real else 120, r[0] != "start") for r in runs)
    print(out.read_text(encoding="utf-8") if out.exists() else "The test did not start")
    if (code or o.real) and (work / "log.txt").exists(): print((work / "log.txt").read_text(encoding="utf-8")[-4000:])
finally: shutil.rmtree(work, ignore_errors=True)
sys.exit(code)
