# SuperSmashLike

基于 Unity 2022.3.62f3 的平台格斗游戏（毕业设计）。玩法参考《任天堂明星大乱斗》：累积百分比伤害，击飞对手出界判负。

## 功能概览

- 6 名角色（近战 / 远程定位），5 个舞台（默认 3 个可选）
- 本地 1v1、4 人同屏、vs CPU（4 档难度）
- 护盾、Parry、Tech、抓取、4 向投
- 训练模式：伤害飘字、判定框、帧数据、木桩冻结
- 结算排名、对战记录（最近 50 场，本地 JSON）
- 设置：画面 / 音频 / 按键重绑定 / 游戏规则
- 对象池化特效、SpriteAtlas、运行时分配优化

## 环境

- Unity 2022.3.62f3 (LTS)
- C# (.NET Standard 2.1)
- Input System（`Assets/_Game/Input/Controls.inputactions`）

## 运行

1. 用 Unity Hub 以 2022.3.62f3 打开本目录。
2. 打开 `Assets/_Game/Scenes/BattleTest.unity`。
3. 点击 Play。
4. 主菜单可进入：本地对战 / vs CPU / 训练模式 / 设置 / 对战记录。

已构建版本：`Builds/Windows/SuperSmashLike.exe`。

## 构建

Unity 菜单：`Tools/SuperSmashLike/50. Build Windows (M10-D3)`

也可用批处理调用该方法（`-batchmode -quit -projectPath <项目路径> -executeMethod SuperSmashLike.EditorTools.BuildScript.BuildWindows`；需先关闭编辑器，本次验收使用编辑器菜单构建）。

- 产物：`Builds/Windows/SuperSmashLike.exe`
- 构建报告：`Builds/build_report.json`
- 构建前关闭已打开的编辑器，避免工程锁

## 操作

- P1 / P2 键盘，支持手柄
- 具体按键见游戏内 设置 → 按键，可重绑定

## 目录

- `Assets/_Game/Scripts/`：Core / Character / Combat / Input / Managers / Stage / Data / Training / UI / Editor
- `Assets/_Game/Prefabs/`、`Assets/_Game/ScriptableObjects/`、`Assets/_Game/Scenes/`
- `Docs/`：设计、实施、测试与发布文档

## 文档

- `Docs/01_系统架构设计.md`
- `Docs/02_核心系统详细设计.md`
- `Docs/06_API参考手册.md`
- `Docs/11_项目实施计划.md`
- `Docs/12_逐日实施清单.md`
- `Docs/16_功能清单与进度追踪.md`
- `Docs/21_Bug排障记录合集.md`
- `Docs/22_发布自测与展示材料.md`

## 当前状态

- M1-M10 达成（2026-10-21），Windows x64 Release 构建 426.5 MB / 0 error
- 自动化回归：3 舞台 x 4 人 3/3，0 error / 0 exception
- 待人工 Beta B1-B8（见 `Docs/22` 第五节）

## 已知限制

- 编辑器内 ProfilerRecorder 的 Batches / SetPass 返回 -1，DrawCall 以 Profiler 人工复核为准
- 编辑器 FPS 仅作相对比较，不代表最终玩家机器帧率
