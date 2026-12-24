"""Crea dist/PulsantPC-Setup-<versione>.exe. Uso: python installer/build.py"""
import hashlib, re, shutil, subprocess, zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
BUILD, DIST = ROOT / "installer" / "build", ROOT / "dist"
CABLE = ROOT / "installer" / "terzi" / "VBCABLE_Driver_Pack46.zip"
CABLE_SHA256 = "bc44e8974191a5a2427d6c979e2dab08dbb09925f3f435dfa2f0ba3e45b6eb90"  # da vb-audio.com, 24/12/2026
ISCC = Path(r"C:\Program Files (x86)\Inno Setup 6\ISCC.exe")

version = re.search(r"<Version>(.+?)</Version>", (ROOT / "host/Directory.Build.props").read_text("utf-8")).group(1)
if hashlib.sha256(CABLE.read_bytes()).hexdigest() != CABLE_SHA256:
    raise SystemExit("Il pacchetto VB-CABLE non e' quello originale: mi fermo.")
shutil.rmtree(BUILD, ignore_errors=True)
# Con .NET incluso: sugli altri PC non serve installare altro
subprocess.run(["dotnet", "publish", ROOT / "host/PulsantPC.App", "-c", "Release", "-r", "win-x64", "--self-contained",
                "-p:DebugType=none", "-o", BUILD / "app", "-v", "q", "--nologo"], check=True)
shutil.copy(ROOT / "LICENSE.txt", BUILD / "app")
with zipfile.ZipFile(CABLE) as package:
    package.extractall(BUILD / "vbcable")
subprocess.run([ISCC, "/Qp", f"/DAppVersion={version}", f"/DSrcDir={BUILD / 'app'}", f"/DCableDir={BUILD / 'vbcable'}",
                f"/DOutDir={DIST}", ROOT / "installer/PulsantPC.iss"], check=True)
setup = DIST / f"PulsantPC-Setup-{version}.exe"
print(setup, f"{setup.stat().st_size / 1e6:.0f} MB")
