"""资产注册表：每个资产 id -> 生成函数 + 规格里的尺寸说明（写清单时用）。"""
ASSETS = {}


def asset(asset_id, spec="", group="", view=None):
    def deco(fn):
        ASSETS[asset_id] = {"fn": fn, "spec": spec, "group": group, "view": view}
        return fn
    return deco
