import ctypes
from ctypes import wintypes

user32 = ctypes.windll.user32
kernel32 = ctypes.windll.kernel32

DESKTOP_ENUMERATE = 0x0040
DESKTOP_READOBJECTS = 0x0001
DESKTOP_WRITEOBJECTS = 0x0080
GENERIC_ALL = 0x10000000

h_def = user32.OpenDesktopW("Default", 0, False, 0x01FF) # MAXIMUM_ALLOWED or DESKTOP_ALL_ACCESS
print("OpenDesktopW 'Default':", h_def)

if h_def:
    # Switch thread desktop
    tid = kernel32.GetCurrentThreadId()
    orig_desk = user32.GetThreadDesktop(tid)
    res = user32.SetThreadDesktop(h_def)
    print("SetThreadDesktop to Default result:", res)
    
    if not res:
        err = kernel32.GetLastError()
        print("GetLastError:", err)
    
    found = []
    def enum_cb(hwnd, lparam):
        length = user32.GetWindowTextLengthW(hwnd)
        if length > 0:
            buff = ctypes.create_unicode_buffer(length + 1)
            user32.GetWindowTextW(hwnd, buff, length + 1)
            title = buff.value
        else:
            title = ""
        pid = wintypes.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
        if pid.value == 17980 or "rekordbox" in title.lower():
            found.append((hwnd, pid.value, title))
        return True

    WNDENUMPROC = ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
    user32.EnumDesktopWindows(h_def, WNDENUMPROC(enum_cb), 0)
    print(f"EnumDesktopWindows found {len(found)} matching windows:")
    for h, p, t in found:
        print(f"HWND: 0x{h:08X} | PID: {p} | Title: '{t}'")
    
    user32.CloseDesktop(h_def)
