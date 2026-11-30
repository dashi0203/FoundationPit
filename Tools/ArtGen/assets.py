"""汇总所有资产模块。顺序 = 优先级（玩法必需的在前）。"""
from registry import ASSETS  # noqa: F401
import assets_core  # noqa: F401  platform / landing / headframe / winch_house
import assets_cargo  # noqa: F401
import assets_town  # noqa: F401
import assets_under  # noqa: F401
import assets_misc  # noqa: F401


def build(asset_id):
    m = ASSETS[asset_id]["fn"]()
    m.name = asset_id
    return m
