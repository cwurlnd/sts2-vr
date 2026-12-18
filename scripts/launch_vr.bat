@echo off
rem Place this file next to SlayTheSpire2.exe. Start SteamVR (or your OpenXR runtime) first.
"%~dp0SlayTheSpire2.exe" --rendering-driver vulkan --xr-mode on %*
