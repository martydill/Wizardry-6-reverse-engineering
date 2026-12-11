"""Name lookups that link map data to SCENARIO.DBS records and message text.

SCENARIO.DBS is addressed through two headers, as WROOT 0x0882 does:
MASTER.HDR holds the record size of each type (u16[20]), and DISK.HDR holds
the base offset of each type (u32[10] from file offset +4).

Record types used by map events:
  1  items       (74 bytes)  name at +0x00, 16 bytes
  4  monsters    (222 bytes) four 16-byte names at +0x00 (singular, plural,
                             unidentified singular, unidentified plural)
  5  NPCs        (142 bytes) name at +0x00
  7  treasure    (40 bytes)  6 x (u16 a, u16 b, u8 kind, u8 chance%) entries,
                             then u16 trap mask (+0x24), +0x26, u8 trap mode (+0x27)

Treasure entries are decoded as WTREA 0x951D handles them:
  kind 1 = gold: random(a - b) + b (range b..a-1, or exactly a if a == b),
           shared between the living party members
  kind 2 = item: item id a + random(b)
  kind 4 = experience: a * b, given to each living member
Each entry is rolled independently: it happens if random(100) < chance.
The trap mask selects one of the 16 trap names (messages 5300..5315).

Messages: load_message_records() gives every message ID one record each, as
WROOT 0x677 reads it. That includes the system strings below 10000.
"""
from __future__ import annotations

import struct
from functools import lru_cache
from pathlib import Path

GAMEDATA = Path("gamedata")
TRAP_NAME_BASE = 5300
CONDITION_NAME_BASE = 5250  # condition k at character +0x122+k


def _find(gd: Path, name: str) -> Path:
    for p in gd.iterdir():
        if p.name.lower() == name.lower():
            return p
    raise FileNotFoundError(name)


class ScenarioNames:
    def __init__(self, gamedata: Path = GAMEDATA):
        gd = Path(gamedata)
        self.scen = _find(gd, "scenario.dbs").read_bytes()
        self.sizes = struct.unpack("<20H", _find(gd, "master.hdr").read_bytes()[:40])
        self.bases = list(struct.unpack("<10I", _find(gd, "disk.hdr").read_bytes()[4:44]))
        self._gd = gd
        self._msgs = None

    def record(self, rtype: int, index: int) -> bytes | None:
        size, base = self.sizes[rtype], self.bases[rtype]
        end = self.bases[rtype + 1] if rtype + 1 < len(self.bases) else len(self.scen)
        off = base + index * size
        if index < 0 or off + size > end:
            return None
        return self.scen[off: off + size]

    @staticmethod
    def _cstr(b: bytes) -> str:
        return b.split(b"\0")[0].decode("latin1").strip()

    def item(self, i: int) -> str:
        r = self.record(1, i)
        return self._cstr(r[:16]) if r else f"item#{i}"

    def monster(self, i: int) -> str:
        r = self.record(4, i)
        return self._cstr(r[:16]) if r else f"monster#{i}"

    def npc(self, i: int) -> str:
        r = self.record(5, i)
        return self._cstr(r[:16]) if r else f"npc#{i}"

    def treasure(self, i: int) -> dict | None:
        r = self.record(7, i)
        if r is None:
            return None
        entries = []
        for k in range(6):
            a, b, kind, pct = struct.unpack_from("<HHBB", r, k * 6)
            if kind == 0 and a == 0 and b == 0:
                continue
            entries.append((a, b, kind, pct))
        trap_mask = struct.unpack_from("<H", r, 0x24)[0]
        return dict(entries=entries, trap_mask=trap_mask, trap_mode=r[0x27], unknown_26=r[0x26])

    def treasure_text(self, i: int) -> str:
        t = self.treasure(i)
        if t is None:
            return f"treasure#{i}"
        parts = []
        for a, b, kind, pct in t["entries"]:
            chance = "" if pct >= 100 else f" ({pct}%)"
            if kind == 1:
                gold = f"{a}" if a <= b else f"{b}-{a - 1}"
                parts.append(f"{gold} gold{chance}")
            elif kind == 2:
                name = self.item(a) if b <= 1 else f"{self.item(a)}..+{b - 1}"
                parts.append(name + chance)
            elif kind == 4:
                parts.append(f"{a * b} exp{chance}")
            else:
                parts.append(f"kind{kind}({a},{b}){chance}")
        if t["trap_mode"] and t["trap_mask"] > 1:  # bit 0 is "NO TRAP"
            traps = [self.message(TRAP_NAME_BASE + k) for k in range(16) if t["trap_mask"] >> k & 1]
            parts.append("trap: " + "/".join(traps))
        return ", ".join(parts) or "empty"

    # ---- messages ----
    def messages(self) -> dict:
        if self._msgs is None:
            try:
                import sys
                root = str(Path(__file__).resolve().parent.parent)
                if root not in sys.path:  # allow running scripts from loaders/
                    sys.path.append(root)
                from bane.data.message_parser import load_message_records
                self._msgs = load_message_records(self._gd)
            except Exception:  # message files missing or parser unavailable
                self._msgs = {}
        return self._msgs

    def message(self, mid: int, limit: int = 60) -> str:
        t = self.messages().get(mid)
        if t is None:
            return f"msg {mid}"
        t = " ".join(t.replace("^", " ").replace("_", " ").split())
        return t if len(t) <= limit else t[: limit - 3] + "..."


@lru_cache(maxsize=None)
def get_names(gamedata: str = "gamedata") -> ScenarioNames | None:
    try:
        return ScenarioNames(Path(gamedata))
    except (FileNotFoundError, struct.error):
        return None
