@echo off
for /F %%a in ('dir /A:D /B "%userprofile%\.nuget\packages\xxxxxname*"') do (
echo remove %userprofile%\.nuget\packages\%%a
rmdir /S /Q %userprofile%\.nuget\packages\%%a
)



