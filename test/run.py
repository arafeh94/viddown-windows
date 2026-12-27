"""Tests VidDown for Windows, away from the person at this PC. Run build.ps1 first.

    python test/run.py [--shots folder [--design windows.png]] [--real link ...] [--share folder of the My Apps project]

Everything happens in a temporary folder. Windows open on a desktop of their own, which nobody sees and which has neither mouse nor keyboard; the test of the window has its own
clipboard too. The installed VidDown and its data are not touched. --real downloads from the real sites and deletes the files again. --share tests the list of all devices with the server of My Apps
(github.com/arafeh94/myapps, cloud/ with its packages, Node and mysqld), started here with an empty database.
--share folder --drive port opens one VidDown for that server, already running (--at server control, when not at its usual ports), and does what http://127.0.0.1:<port>/ is asked: test/Drive.cs.
"""
import argparse, ctypes, json, os, shutil, subprocess, sys, tempfile, urllib.request
from pathlib import Path
sys.stdout.reconfigure(encoding="utf-8")
o = argparse.ArgumentParser(); o.add_argument("--shots", type=Path); o.add_argument("--design", type=Path); o.add_argument("--real", nargs="+"); o.add_argument("--share", type=Path); o.add_argument("--drive", type=int); o.add_argument("--at", nargs=2, default=["http://127.0.0.1:8098", "http://127.0.0.1:8097"]); o = o.parse_args()
HERE = Path(__file__).resolve().parent; APP = HERE.parent / "dist/VidDown"; FW = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319"
server = None; work = Path(tempfile.mkdtemp(prefix="viddown-test-")); code = 1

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
    subprocess.run([FW / "csc.exe", "-nologo", "-codepage:65001", "-langversion:5", f"-win32manifest:{HERE.parent}/src/app.manifest", f"-out:{work}/test.exe", *refs, HERE / "Test.cs", HERE / "Share.cs", HERE / "Drive.cs"], check=True)
    if o.shots: o.shots.mkdir(parents=True, exist_ok=True)
    runs = [["real", work, out, APP / "engine", *o.real]] if o.real else [["unit", work, out], ["start", work, out, APP / "VidDown.exe"], ["ui", work, out, *([o.shots.resolve()] if o.shots else []), *([o.design.resolve()] if o.shots and o.design else [])]]
    if o.share: # the real server on this PC, with a stand-in for My Apps: docs/files.md of the My Apps project, section 6
        subprocess.run([sys.executable, o.share / "cloud/test/stand-in/build.py", work / "stand-in"], check=True, stdout=subprocess.DEVNULL)
        if o.drive: at = dict(zip(("server", "control"), o.at)); print(f"VidDown listens at http://127.0.0.1:{o.drive}/ (test/Drive.cs)", flush=True)
        else: server = subprocess.Popen(["node", o.share / "cloud/test/files-server.js"], stdout=subprocess.PIPE, text=True, env={**os.environ, "PORTS": "0,0"}); at = json.loads(server.stdout.readline() or sys.exit("The server did not start"))
        runs = [["drive", work, out, at["server"], at["control"], work / "stand-in/MyApps.exe", str(o.drive), APP / "engine"]] if o.drive else [["share", work, out, at["server"], at["control"], work / "stand-in/MyApps.exe", *([o.shots.resolve()] if o.shots else []), *([o.design.resolve()] if o.shots and o.design else [])]]
    code = max(apart([work / "test.exe", *r], 4 * 3600 if o.drive else 900 if o.real or o.share else 120, r[0] != "start") for r in runs)
    print(out.read_text(encoding="utf-8") if out.exists() else "The test did not start")
    if (code or o.real or o.share) and (work / "log.txt").exists(): print((work / "log.txt").read_text(encoding="utf-8")[-4000:])
finally:
    if server:
        try: print("Server errors:", urllib.request.urlopen(at["control"] + "/errors", timeout=5).read().decode()); urllib.request.urlopen(at["control"] + "/quit", timeout=5).read(); server.wait(30)
        except Exception: server.kill()
    shutil.rmtree(work, ignore_errors=True)
sys.exit(code)
