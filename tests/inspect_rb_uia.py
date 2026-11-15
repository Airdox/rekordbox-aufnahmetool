import ctypes
from ctypes import wintypes
import time

user32 = ctypes.windll.user32
kernel32 = ctypes.windll.kernel32

h_def = user32.OpenDesktopW("Default", 0, False, 0x01FF)
print("OpenDesktopW:", h_def)
res = user32.SetThreadDesktop(h_def)
print("SetThreadDesktop:", res)

# Find rekordbox main window
rb_hwnd = None
def enum_cb(hwnd, lparam):
    global rb_hwnd
    length = user32.GetWindowTextLengthW(hwnd)
    if length > 0:
        buff = ctypes.create_unicode_buffer(length + 1)
        user32.GetWindowTextW(hwnd, buff, length + 1)
        title = buff.value
    else:
        title = ""
    pid = wintypes.DWORD()
    user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
    if pid.value == 17980 and title == "rekordbox":
        rb_hwnd = hwnd
        return False
    return True

WNDENUMPROC = ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
user32.EnumDesktopWindows(h_def, WNDENUMPROC(enum_cb), 0)

print(f"rekordbox HWND: 0x{rb_hwnd:08X}")

# Let's check child windows of rb_hwnd
children = []
def child_cb(hwnd, lparam):
    length = user32.GetWindowTextLengthW(hwnd)
    buff = ctypes.create_unicode_buffer(length + 1)
    user32.GetWindowTextW(hwnd, buff, length + 1)
    cls_buff = ctypes.create_unicode_buffer(256)
    user32.GetClassNameW(hwnd, cls_buff, 256)
    children.append((hwnd, cls_buff.value, buff.value))
    return True

WNDENUMCHILDPROC = ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
user32.EnumChildWindows(rb_hwnd, WNDENUMCHILDPROC(child_cb), 0)

print(f"Total child windows: {len(children)}")
for h, c, t in children[:25]:
    print(f"Child HWND: 0x{h:08X} | Class: '{c}' | Title: '{t}'")
