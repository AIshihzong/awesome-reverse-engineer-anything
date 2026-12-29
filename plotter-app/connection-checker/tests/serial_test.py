"""Plays the plotter on a COM port: serial_test.py MODE LINK COMMAND...
Makes a terminal pair, links its end at LINK, runs COMMAND MODE and checks what arrives."""
import os, pty, select, signal, subprocess, sys, time, tty
mode, link, cmd = sys.argv[1], sys.argv[2], sys.argv[3:]
m, s = pty.openpty(); tty.setraw(m); tty.setraw(s)
if os.path.islink(link): os.unlink(link)
os.symlink(os.ttyname(s), link)
p = subprocess.Popen(cmd + [mode], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True, start_new_session=True)
got = b""; end = time.time() + 25
while time.time() < end and p.poll() is None:
    if mode == "job" and select.select([m], [], [], .2)[0]: got += os.read(m, 4096)
    elif mode != "job": time.sleep(.2)   # a plotter that accepts nothing
hung = p.poll() is None
if hung: os.killpg(p.pid, signal.SIGKILL)
while mode == "job" and select.select([m], [], [], .3)[0]: got += os.read(m, 4096)
out = ('' if hung else p.communicate()[0]).strip().splitlines()[-1:]
ok = not hung and out and {"job": out[0].startswith("sent") and got == bytes(32 + i % 90 for i in range(1500)),
    "stall": "not accepting" in out[0], "stop": out[0].startswith("stopped")}[mode]
print("PASS" if ok else "FAIL", mode, "hung" if hung else "", out, len(got)); sys.exit(not ok)
