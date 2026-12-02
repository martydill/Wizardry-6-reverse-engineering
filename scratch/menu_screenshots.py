"""Render Bane engine menu screens headlessly and save screenshots.

Usage: uv run python scratch/menu_screenshots.py <out_dir> <prefix>
"""
import os
import sys
from pathlib import Path

os.environ.setdefault("SDL_VIDEODRIVER", "dummy")
os.environ.setdefault("SDL_AUDIODRIVER", "dummy")

import pygame

import bane.engine.renderer as renderer_mod
from bane.engine.config import EngineConfig
from bane.engine.engine import Engine
from bane.ui.exploration import ExplorationState
from bane.ui.main_menu import MainMenuState


class _StubMaze:
    """Stand-in for the maze when gamedata/ is not available."""

    maps: dict = {}

    def load_map(self, level: int) -> None:
        self.maps[level] = None

    def get_wall(self, *args) -> int:
        return 0


class _Stub3D:
    def __init__(self, *args, **kwargs) -> None:
        self.maze = _StubMaze()


class _Char:
    def __init__(self, name, hp, hp_max, sp, sp_max, alive=True):
        self.name, self.hp_current, self.hp_max = name, hp, hp_max
        self.sp_current, self.sp_max, self._alive = sp, sp_max, alive

    def is_alive(self) -> bool:
        return self._alive


def _stub_dungeon_view(self, dungeon, position) -> None:
    """Draw a simple corridor so the viewport is not empty."""
    from bane.engine.renderer import VIEWPORT_H, VIEWPORT_W, VIEWPORT_X, VIEWPORT_Y
    s = self.internal
    vx, vy, vw, vh = VIEWPORT_X, VIEWPORT_Y, VIEWPORT_W, VIEWPORT_H
    pygame.draw.rect(s, (30, 30, 40), (vx, vy, vw, vh // 2))
    pygame.draw.rect(s, (40, 40, 50), (vx, vy + vh // 2, vw, vh - vh // 2))
    for i, inset in enumerate((0, 28, 52, 70)):
        shade = 100 - i * 20
        pygame.draw.rect(s, (shade, int(shade * 0.8), int(shade * 0.6)),
                         (vx + inset, vy + inset * vh // vw, vw - 2 * inset,
                          vh - 2 * inset * vh // vw), 1)


renderer_mod.Renderer3D = _Stub3D
renderer_mod.Renderer.render_dungeon_view = _stub_dungeon_view

SAMPLE_PARTY = [
    _Char("Grimwald", 24, 30, 0, 0), _Char("Seraphine", 12, 18, 9, 12),
    _Char("Tobin", 20, 20, 0, 0), _Char("Mirelle", 9, 15, 14, 14),
    _Char("Dorn", 0, 22, 0, 0, alive=False), _Char("Lyss", 16, 17, 6, 10),
]


def snap(engine: Engine, path: Path) -> None:
    engine.renderer.begin_frame()
    engine.state_machine.process_pending()
    engine.state_machine.render(engine.renderer.internal)
    engine.renderer.end_frame()
    pygame.image.save(engine.screen, str(path))
    print("saved", path)


def main() -> None:
    out, prefix = Path(sys.argv[1]), sys.argv[2]
    out.mkdir(parents=True, exist_ok=True)
    engine = Engine(EngineConfig(window_width=960, window_height=600, scale_factor=3))
    if engine.config.gamedata_path.exists():
        engine.resources.load_all()
    else:
        engine.resources._characters = SAMPLE_PARTY
    engine.state_machine.push(MainMenuState, engine=engine)
    engine.state_machine.process_pending()
    engine.state_machine.update(0.0)
    snap(engine, out / f"{prefix}_main_menu.png")
    engine.state_machine.push(ExplorationState, engine=engine)
    engine.state_machine.process_pending()
    snap(engine, out / f"{prefix}_exploration.png")
    if hasattr(engine.state_machine.current, "debug_text"):
        engine.renderer.begin_frame()
        engine.state_machine.render(engine.renderer.internal)
        engine._render_debug_overlay()
        engine.renderer.end_frame()
        pygame.image.save(engine.screen, str(out / f"{prefix}_exploration_debug.png"))
    engine.shutdown()


if __name__ == "__main__":
    main()
