# Kenney Pixel Shmup

| 项 | 值 |
|---|---|
| 来源 | [Pixel Shmup](https://kenney.nl/assets/pixel-shmup) |
| 作者 | Kenney（www.kenney.nl） |
| 版本 | 1.1（创建于 2021-11-01） |
| 授权 | **CC0 1.0** —— 可用于个人、教育、商业项目，可修改可再分发 |
| 署名 | 非强制，但建议在结题报告/游戏内保留「Art by Kenney」 |
| 授权原文 | [随包许可原文](source/License.txt) |
| 用途 | 开发阶段的飞机与地形素材 |
| 登记 | [`docs/02-design/素材台账.md`](../../../docs/02-design/素材台账.md) |

## 内容与规格

| 目录 | 内容 | 规格 |
|---|---|---|
| `source/Ships/` | 24 架飞机（单图） | **32 × 32** |
| `source/Tiles/` | 120 个地形块（单图） | **16 × 16** |
| `source/Tilemap/` | 图集 `ships.png` / `tiles.png`（含 packed 版） | 图集，块间距 1px |
| `source/Tilesheet (*).txt` | 图集切分参数 | — |
| `source/Preview.png`、`source/Sample.png` | 预览图，**不要导入 Unity** | — |

## 使用范围

包内提供飞机和地形。弹丸、爆炸、尾焰、界面、字体与音频须另行登记来源。归档中的预览图和示例图无需导入游戏。

## 导入约定

导出目标和检查步骤见[素材台账](../../../docs/02-design/素材台账.md)。飞机使用 32 × 32 像素，地形使用 16 × 16 像素，按 32 PPU 导入。切片前核实是否使用紧密排列的 packed 版。
