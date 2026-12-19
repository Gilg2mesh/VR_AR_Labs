@echo off
setlocal
set "UNITY_EDITOR=C:\Program Files\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe"
set "META_SIM=C:\Program Files\MetaXRSimulator\v207.1"
if not exist "%UNITY_EDITOR%" (
  echo Unity Editor 6000.7.1f1 was not found. Install it through Unity Hub.
  pause
  exit /b 1
)
if not exist "%META_SIM%\meta_openxr_simulator.json" (
  echo Install the official Meta XR Simulator 207.1 first. See README_LAB5_UK.md.
  pause
  exit /b 1
)
if exist "%~dp0Temp\UnityLockfile" (
  echo This project is already open in Unity. Save your work and close its Editor first.
  pause
  exit /b 1
)
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0Server\Lab5\Start_Server.ps1"
if errorlevel 1 (
  echo Local Lab 5 server could not start. See the message above.
  pause
  exit /b 1
)
rem This runtime override is inherited only by the new processes.
set "XR_RUNTIME_JSON=%META_SIM%\meta_openxr_simulator.json"
start "" "%META_SIM%\MetaXRSimulator.exe"
start "" "%UNITY_EDITOR%" -force-d3d11 -projectPath "%~dp0." -executeMethod VRLabs.Editor.Lab5WorkshopBuilder.OpenScene
echo Local REST service: http://127.0.0.1:8765
echo In Meta XR Simulator select Bedroom, Controller for BOTH Left and Right, and Point and click ON.
echo Use the ENG keyboard layout, then press Play in Unity.
endlocal
