"""Capture the game's own 3D view at chosen party positions, using DOSBox.

For each requested position this writes a SAVEGAME.DBS (NEWGAME.DBS plus two
roster characters, see make_savegame.py), starts WROOT.EXE under DOSBox on an
Xvfb display, chooses RESUME SAVED GAME, presses Enter at the icon-word prompt,
and saves the 176x112 maze viewport (at 72,32 of the 320x200 screen).

A window manager (for example evilwm) must be running on the display so DOSBox
gets keyboard focus. DOSBox shows the screen at 2x, centred in a 1024x768 root.

usage: python3 -I capture_view.py GAMEDIR WORKDIR OUTDIR MAP,COL,ROW,FACING [...]
       [--display :97] [--extra-patch FILE:OFFSET:HEX]
"""
import argparse, os, shutil, subprocess, sys, time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_savegame  # noqa: E402


def run(env, *args):
    subprocess.run(list(args), env=env, check=False)


def click(env, x, y):
    run(env, "xdotool", "mousemove", str(x), str(y)); time.sleep(0.3)
    run(env, "xdotool", "mousedown", "1"); time.sleep(0.2)
    run(env, "xdotool", "mouseup", "1"); time.sleep(1.0)


def key(env, k):
    run(env, "xdotool", "keydown", k); time.sleep(0.4)
    run(env, "xdotool", "keyup", k); time.sleep(1.0)


def capture(a, gdir, conf, spec, env):
    m, col, row, facing = (int(v) for v in spec.split(","))
    make_savegame.write(os.path.join(a.game, "newgame.dbs"), os.path.join(a.game, "pcfile.dbs"),
                        os.path.join(gdir, "savegame.dbs"), m, col, row, facing, [0, 1])
    p = subprocess.Popen(["dosbox", "-conf", conf], env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    try:
        time.sleep(3)
        click(env, 500, 400)
        key(env, "space")
        time.sleep(4)
        click(env, 352, 527)          # RESUME SAVED GAME
        time.sleep(2)
        key(env, "Return")            # icon-word prompt
        time.sleep(a.wait)
        run(env, "xdotool", "mousemove", "1010", "760")
        time.sleep(0.5)
        full = os.path.join(a.outdir, "root.png")
        subprocess.run(["import", "-window", "root", full], env=env, check=True)
    finally:
        p.kill(); p.wait()
    name = f"m{m}_{col}_{row}_f{facing}"
    subprocess.run(["convert", full, "-crop", "640x400+191+183", "+repage",
                    os.path.join(a.outdir, name + "_screen.png")], check=True)
    # The maze window at 1x (PIL nearest; ImageMagick's -sample 50% picks the other pixel phase).
    from PIL import Image
    Image.open(os.path.join(a.outdir, name + "_screen.png")).convert("RGB").crop((144, 64, 496, 288)) \
        .resize((176, 112), Image.NEAREST).save(os.path.join(a.outdir, name + ".png"))
    os.remove(full)
    print(name, flush=True)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("game"); ap.add_argument("work"); ap.add_argument("outdir")
    ap.add_argument("positions", nargs="+")
    ap.add_argument("--display", default=":97"); ap.add_argument("--wait", type=float, default=4)
    a = ap.parse_args()
    a.outdir = os.path.abspath(a.outdir)
    os.makedirs(a.outdir, exist_ok=True)
    work = os.path.abspath(a.work)
    gdir = os.path.join(work, "game")
    if not os.path.isdir(gdir):
        shutil.copytree(a.game, gdir)
    conf = os.path.join(work, "dosbox.conf")
    open(conf, "w").write(f"""[sdl]
output=surface
autolock=false
[dosbox]
machine=ega
[cpu]
cycles=30000
[mixer]
nosound=true
[speaker]
pcspeaker=false
[autoexec]
mount c {gdir}
c:
wroot
""")
    env = dict(os.environ, DISPLAY=a.display, SDL_AUDIODRIVER="dummy")
    for spec in a.positions:
        capture(a, gdir, conf, spec, env)


if __name__ == "__main__":
    main()
