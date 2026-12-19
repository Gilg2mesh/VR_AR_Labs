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
  echo Install the official Meta XR Simulator 207.1 first. See README_LAB3_UK.md.
  pause
  exit /b 1
)
if exist "%~dp0Temp\UnityLockfile" (
  echo This project is already open in Unity. Save your work and close its Editor first.
  echo Then run this file again so Unity receives the simulator runtime setting.
  pause
  exit /b 1
)
rem This override is inherited only by the new Editor process; system settings are unchanged.
set "XR_RUNTIME_JSON=%META_SIM%\meta_openxr_simulator.json"
start "" "%META_SIM%\MetaXRSimulator.exe"
start "" "%UNITY_EDITOR%" -force-d3d11 -projectPath "%~dp0." -executeMethod VRLabs.Editor.Lab3WorkshopBuilder.OpenScene
echo Select Bedroom and Controller for both hands in Meta XR Simulator, then press Play in Unity.
endlocal
