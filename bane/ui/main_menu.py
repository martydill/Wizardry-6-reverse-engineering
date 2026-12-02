"""Main menu screen state."""

from __future__ import annotations

from typing import TYPE_CHECKING, Any

import pygame

from bane.engine.renderer import (
    COLOR_TEXT_DIM,
    COLOR_TEXT_HIGHLIGHT,
    ORIGINAL_WIDTH,
)
from bane.engine.state_machine import State, StateMachine

if TYPE_CHECKING:
    from bane.engine.engine import Engine


# Only list items that actually do something. Add Continue / Load Game /
# Options back here once they are implemented.
MENU_ITEMS = [
    "New Game",
    "Quit",
]

TITLE_TEXT = "WIZARDRY VI"
SUBTITLE_TEXT = "Bane of the Cosmic Forge"


class MainMenuState(State):
    """Title screen and main menu."""

    def __init__(self, state_machine: StateMachine) -> None:
        super().__init__(state_machine)
        self._engine: Engine | None = None
        self._selected = 0

    def on_enter(self, **kwargs: Any) -> None:
        self._engine = kwargs.get("engine")

    def handle_input(self, events: list[pygame.event.Event]) -> None:
        for event in events:
            if event.type == pygame.KEYDOWN:
                if event.key == pygame.K_UP:
                    self._selected = (self._selected - 1) % len(MENU_ITEMS)
                elif event.key == pygame.K_DOWN:
                    self._selected = (self._selected + 1) % len(MENU_ITEMS)
                elif event.key in (pygame.K_RETURN, pygame.K_SPACE):
                    self._select_item()
                elif event.key == pygame.K_ESCAPE:
                    if self._engine:
                        self._engine.running = False

    def _select_item(self) -> None:
        item = MENU_ITEMS[self._selected]
        if item == "Quit" and self._engine:
            self._engine.running = False
        elif item == "New Game":
            from bane.ui.exploration import ExplorationState
            self.state_machine.push(ExplorationState, engine=self._engine)

    def update(self, dt: float) -> None:
        pass

    def render(self, surface: pygame.Surface) -> None:
        surface.fill((10, 5, 20))

        renderer = self._engine.renderer if self._engine else None
        if renderer is None:
            return

        # Title
        renderer.draw_text_centered(TITLE_TEXT, 60, COLOR_TEXT_HIGHLIGHT)
        renderer.draw_text_centered(SUBTITLE_TEXT, 72, COLOR_TEXT_DIM)

        # Menu items. The selection marker is drawn separately so the label
        # itself stays centered and does not jump when the selection moves.
        menu_y = 110
        for i, item in enumerate(MENU_ITEMS):
            selected = i == self._selected
            color = COLOR_TEXT_HIGHLIGHT if selected else COLOR_TEXT_DIM
            y = menu_y + i * 14
            renderer.draw_text_centered(item, y, color)
            if selected:
                text_w = renderer.font.size(item)[0]
                marker_x = (ORIGINAL_WIDTH - text_w) // 2 - 8
                renderer.draw_text(">", marker_x, y, color)
