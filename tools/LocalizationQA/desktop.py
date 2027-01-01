"""Start the Windows QA player on its own desktop, without switching user input."""
import _winapi
from contextlib import ExitStack
import ctypes as ct
from ctypes import wintypes as wt
import os
import subprocess
import time
import uuid


# subprocess.STARTUPINFO does not expose STARTUPINFOW.lpDesktop. SW_HIDE
# alone only affects the initial window, not Unity's later focus/cursor changes.
class StartupInfo(ct.Structure):
    _fields_ = [
        ("cb", wt.DWORD), ("lpReserved", wt.LPWSTR), ("lpDesktop", wt.LPWSTR),
        ("lpTitle", wt.LPWSTR), ("dwX", wt.DWORD), ("dwY", wt.DWORD),
        ("dwXSize", wt.DWORD), ("dwYSize", wt.DWORD), ("dwXCountChars", wt.DWORD),
        ("dwYCountChars", wt.DWORD), ("dwFillAttribute", wt.DWORD), ("dwFlags", wt.DWORD),
        ("wShowWindow", wt.WORD), ("cbReserved2", wt.WORD), ("lpReserved2", wt.LPVOID),
        ("hStdInput", wt.HANDLE), ("hStdOutput", wt.HANDLE), ("hStdError", wt.HANDLE),
    ]


class ProcessInfo(ct.Structure):
    _fields_ = [("hProcess", wt.HANDLE), ("hThread", wt.HANDLE),
                ("dwProcessId", wt.DWORD), ("dwThreadId", wt.DWORD)]


user32 = ct.WinDLL("user32", use_last_error=True)
user32.CreateDesktopW.argtypes = [wt.LPCWSTR, wt.LPCWSTR, wt.LPVOID, wt.DWORD, wt.DWORD, wt.LPVOID]
user32.CreateDesktopW.restype = wt.HANDLE
user32.CloseDesktop.argtypes = [wt.HANDLE]
user32.GetUserObjectInformationW.argtypes = [wt.HANDLE, ct.c_int, wt.LPVOID, wt.DWORD, wt.LPDWORD]
create_process = ct.WinDLL("kernel32", use_last_error=True).CreateProcessW
create_process.argtypes = [wt.LPCWSTR, wt.LPWSTR, wt.LPVOID, wt.LPVOID, wt.BOOL, wt.DWORD,
                           wt.LPVOID, wt.LPCWSTR, ct.POINTER(StartupInfo), ct.POINTER(ProcessInfo)]
DESKTOP_READOBJECTS = 0x0001
DESKTOP_CREATEWINDOW = 0x0002
UOI_IO = 6
CREATE_UNICODE_ENVIRONMENT = 0x0400


def receives_input(desktop):
    active = wt.BOOL()
    if not user32.GetUserObjectInformationW(desktop, UOI_IO, ct.byref(active), ct.sizeof(active), None):
        raise ct.WinError(ct.get_last_error())
    return bool(active.value)


def _wait(process, args, timeout):
    # Short waits keep Ctrl+C responsive, including while Unity loads a scene.
    deadline = time.monotonic() + timeout
    try:
        while True:
            remaining = max(0, int((deadline - time.monotonic()) * 1000))
            if _winapi.WaitForSingleObject(process, min(remaining, 200)) == _winapi.WAIT_OBJECT_0:
                return _winapi.GetExitCodeProcess(process)
            if time.monotonic() >= deadline:
                raise subprocess.TimeoutExpired(args, timeout)
    except BaseException:
        if _winapi.WaitForSingleObject(process, 0) == _winapi.WAIT_TIMEOUT:
            _winapi.TerminateProcess(process, 1)
            _winapi.WaitForSingleObject(process, _winapi.INFINITE)
        raise


def run_isolated(args, cwd, env, timeout):
    name = "VietnamRuQA_" + uuid.uuid4().hex
    with ExitStack() as cleanup:
        desktop = user32.CreateDesktopW(name, None, None, 0, DESKTOP_READOBJECTS | DESKTOP_CREATEWINDOW, None)
        if not desktop:
            raise RuntimeError(f"Не удалось создать отдельный рабочий стол для игры: {ct.WinError(ct.get_last_error())}")
        cleanup.callback(user32.CloseDesktop, desktop)
        if receives_input(desktop):
            raise RuntimeError("Рабочий стол проверки получает ввод пользователя. Запуск отменён.")

        startup = StartupInfo(cb=ct.sizeof(StartupInfo), lpDesktop=name,
                              dwFlags=subprocess.STARTF_USESHOWWINDOW, wShowWindow=subprocess.SW_HIDE)
        info = ProcessInfo()
        command = ct.create_unicode_buffer(subprocess.list2cmdline(args))
        # create_unicode_buffer adds the second NUL terminating the environment.
        block = ct.create_unicode_buffer("".join(f"{key}={env[key]}\0" for key in sorted(env, key=str.upper)))
        if not create_process(os.fspath(args[0]), command, None, None, False, CREATE_UNICODE_ENVIRONMENT,
                              block, os.fspath(cwd), ct.byref(startup), ct.byref(info)):
            raise ct.WinError(ct.get_last_error())
        cleanup.callback(_winapi.CloseHandle, info.hProcess)
        cleanup.callback(_winapi.CloseHandle, info.hThread)
        return _wait(info.hProcess, args, timeout)
