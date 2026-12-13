@echo off
chcp 65001 >nul
title Desinstalador - SoundMixer Widget
echo ============================================================
echo   DESINSTALAR SOUNDMIXER WIDGET
echo ============================================================
echo.
echo [*] Encerrando o widget se estiver aberto...
taskkill /f /im SoundMixerWidget.exe >nul 2>&1

echo [*] Removendo atalhos...
del /f /q "%USERPROFILE%\Desktop\SoundMixer Widget.lnk" >nul 2>&1
del /f /q "%APPDATA%\Microsoft\Windows\Start Menu\Programs\SoundMixer Widget.lnk" >nul 2>&1

echo [*] Removendo inicializacao com o Windows...
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v "SoundMixerWidget" /f >nul 2>&1

echo [*] Removendo arquivos do programa...
rmdir /s /q "%LOCALAPPDATA%\Programs\SoundMixerWidget" >nul 2>&1
rmdir /s /q "%LOCALAPPDATA%\SoundMixerWidget" >nul 2>&1

echo.
echo [OK] SoundMixer Widget desinstalado com sucesso!
pause
