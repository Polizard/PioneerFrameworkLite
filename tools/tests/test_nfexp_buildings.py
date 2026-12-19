"""NFexp 火箭发射场建筑（发射台 + 综合勤务塔）的内容契约回归。"""
import re
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
NFEXP_DEFS = ROOT / "NFexp" / "1.7" / "Defs"
NFEXP_TEXTURES = ROOT / "NFexp" / "1.7" / "Textures"
LAUNCH_XML = NFEXP_DEFS / "Things_buildings" / "SpaceProject" / "LaunchComplex" / "DMSNF_LaunchPadM.xml"
TOWER_XML = NFEXP_DEFS / "Things_buildings" / "SpaceProject" / "LaunchComplex" / "DMSNF_ServiceTower.xml"

EXPECTED_DEFNAMES = {
    "DMSNF_LaunchpadM",
    "DMSNF_ServiceTower_ArmWest",
    "DMSNF_ServiceTower_ArmEast",
}
SERVICE_TOWER_DEFNAMES = {
    "DMSNF_ServiceTower_ArmWest",
    "DMSNF_ServiceTower_ArmEast",
}

# 无 `Textures/` 前缀、无扩展名、无前导斜杠（多一个 `/` 都不行）。
TEXPATH_RE = re.compile(r"^Things(?:/[A-Za-z0-9_]+)+$")
FORBIDDEN = ("DMS.", "Fortified", "DMS_Category")


def load_defs(path):
    return [child for child in ET.parse(path).getroot() if child.tag == "ThingDef"]


def defs_by_name():
    defs = load_defs(LAUNCH_XML) + load_defs(TOWER_XML)
    return {d.findtext("defName").strip(): d for d in defs}


def graphic_layers(thing_def):
    """返回本体 graphicData 与附加绘制 comp 中的全部图层。"""
    layers = []
    base = thing_def.find("graphicData")
    if base is not None:
        layers.append(base)
    for comp in thing_def.findall("comps/li"):
        layers.extend(comp.findall("graphics/li"))
    return layers


def parse_vector2(text):
    values = text.strip().strip("()").split(",")
    if len(values) != 2:
        raise AssertionError(f"不是二维向量：{text!r}")
    return tuple(float(value.strip()) for value in values)


class BuildingContentContractTests(unittest.TestCase):
    def test_defname_set(self):
        names = [d.findtext("defName").strip() for d in load_defs(LAUNCH_XML) + load_defs(TOWER_XML)]
        self.assertEqual(EXPECTED_DEFNAMES, set(names))
        self.assertEqual(len(names), len(set(names)), "defName 重复")

    def test_sizes(self):
        expected = {
            "DMSNF_LaunchpadM": (5.0, 5.0),
            "DMSNF_ServiceTower_ArmWest": (6.0, 3.0),
            "DMSNF_ServiceTower_ArmEast": (6.0, 3.0),
        }
        by_name = defs_by_name()
        for def_name, size in expected.items():
            with self.subTest(def_name=def_name):
                self.assertEqual(size, parse_vector2(by_name[def_name].findtext("size")))

    def test_texpath_shape(self):
        for def_name, thing_def in defs_by_name().items():
            for layer in graphic_layers(thing_def):
                tex = layer.findtext("texPath").strip()
                with self.subTest(def_name=def_name, tex=tex):
                    self.assertIsNotNone(TEXPATH_RE.fullmatch(tex))
                    self.assertFalse(tex.startswith("/"))
                    self.assertNotIn("Textures/", tex)
                    self.assertFalse(tex.endswith(".png"))

    def test_every_texpath_resolves_under_nfexp(self):
        for def_name, thing_def in defs_by_name().items():
            for layer in graphic_layers(thing_def):
                tex = layer.findtext("texPath").strip()
                with self.subTest(def_name=def_name, tex=tex):
                    png = NFEXP_TEXTURES / f"{tex}.png"
                    self.assertTrue(png.is_file(), f"缺贴图：{png}")

    def test_service_tower_layer_drawsizes_match(self):
        by_name = defs_by_name()
        for def_name in SERVICE_TOWER_DEFNAMES:
            with self.subTest(def_name=def_name):
                layers = graphic_layers(by_name[def_name])
                self.assertEqual(2, len(layers), "勤务塔应恰好有轨道层和塔身层")
                rail_size = parse_vector2(layers[0].findtext("drawSize"))
                body_size = parse_vector2(layers[1].findtext("drawSize"))
                self.assertEqual(rail_size, body_size, "轨道层与塔身层 drawSize 必须完全相等")

    def test_service_tower_drawer_and_ticker(self):
        by_name = defs_by_name()
        for def_name in SERVICE_TOWER_DEFNAMES:
            with self.subTest(def_name=def_name):
                d = by_name[def_name]
                self.assertEqual("RealtimeOnly", d.findtext("drawerType").strip())
                self.assertEqual("Normal", d.findtext("tickerType").strip())

    def test_launchpad_altitude_layer(self):
        """2026-11-30 定：发射台必须高于树木（Building）且低于火箭（BuildingOnTop）。

        原因见交接文档 §11.12：塔架是贴图的北向溢出，与树木同为 Building 海拔时
        会被北边 Section 的树木按 Section 绘制次序盖住。
        """
        d = defs_by_name()["DMSNF_LaunchpadM"]
        self.assertEqual("BuildingBelowTop", d.findtext("altitudeLayer").strip())

    def test_service_tower_label_is_unified(self):
        """2026-11-30 定：两向共用「综合勤务塔」，方向只写在 description 里。"""
        by_name = defs_by_name()
        labels = set()
        for def_name in SERVICE_TOWER_DEFNAMES:
            with self.subTest(def_name=def_name):
                d = by_name[def_name]
                self.assertEqual("综合勤务塔", d.findtext("label").strip())
                self.assertTrue(d.findtext("description").strip(), "description 不能为空")
                labels.add(d.findtext("label").strip())
        self.assertEqual({"综合勤务塔"}, labels, "两向 label 必须完全一致")

    def test_no_cross_package_references(self):
        for path in (LAUNCH_XML, TOWER_XML):
            text = path.read_text(encoding="utf-8")
            for token in FORBIDDEN:
                with self.subTest(path=path.name, token=token):
                    self.assertEqual(0, text.count(token))


if __name__ == "__main__":
    unittest.main()
