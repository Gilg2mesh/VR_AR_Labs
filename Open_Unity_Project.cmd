@echo off
setlocal
set "UNITY_EDITOR=C:\Program Files\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe"
if exist "%UNITY_EDITOR%" (
  start "" "%UNITY_EDITOR%" -projectPath "%~dp0." -openfile "%~dp0Assets\Workshop\Scenes\Lab1_Workshop.unity"
) else (
  echo Open this folder in Unity Hub using Unity 6000.7.1f1.
  pause
)
