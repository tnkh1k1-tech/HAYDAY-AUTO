@echo off
scrcpy.exe --select-usb --video-codec=h264 --video-bit-rate=20M --max-fps=60 --no-audio --turn-screen-off --window-borderless --start-app=com.supercell.hayday
exit /b %errorlevel%
