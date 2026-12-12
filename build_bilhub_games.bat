@echo off
chcp 65001 >nul
cd /d "%~dp0"
powershell -NoExit -NoProfile -ExecutionPolicy Bypass -File "%~dp0build_bilhub_games.ps1"
