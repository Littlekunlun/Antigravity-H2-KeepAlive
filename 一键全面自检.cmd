@echo off
chcp 65001 >nul
title Antigravity H2 保活与全链路 5 项自检 (70秒跨断流实测)
cd /d "%~dp0"
call "%~dp0Antigravity_H2_KeepAlive.cmd" --test --test-wait 70
echo.
echo ============================================================
echo 提示：如需单独排查“裸 HTTP/1.1 空闲几秒断流”，可在终端运行：
echo   Antigravity_H2_KeepAlive.cmd --network --wait 75
echo 如需在 Antigravity 更新后快速检查是否仍强制 HTTP/1.1，可运行：
echo   Antigravity_H2_KeepAlive.cmd --check
echo ============================================================
pause
