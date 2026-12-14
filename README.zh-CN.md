# ImageQuick AI

[English](README.md) · 简体中文 · [第三方组件、模型权重和样图许可](docs/第三方组件.md)

ImageQuick AI 是一款面向 **ComfyUI 出图用户**的 Windows 11 x64 轻量图片预览编辑器。把一批生成图拖进窗口，用方向键挑图，看到多余的物体就直接涂掉。修好的图片存回 PNG 后，还能拖回 ComfyUI，接着用原来的工作流出图。

我平时用 ComfyUI 一次生成很多张图，选片时习惯用方向键逐张翻看。遇到喜欢的图，我往往只想擦掉一处小瑕疵，保存后继续看下一张。

Windows 11 更新后，我用新版系统「照片」擦除物体，有时物体没擦干净，有时背景上还留着明显的痕迹。我也试过一些 AI 修复效果不错的软件，但用它们逐张浏览整个文件夹不太顺手。于是我用 **astra-6.2** 开发了 ImageQuick AI，把选片、局部修复和保存放在同一个窗口里。平时看图只加载浏览所需的组件，等到使用 AI 工具时，才在本机加载模型。

## [1.3.0 更新内容](https://github.com/Moon-NE/ImageQuick-AI/releases/tag/v1.3.0)

这次我使用 **Astra 6.3** 升级了项目架构，重点优化连续看图和修图时的性能。预加载与切图可以共用同一次解码，背景虚化复用计算缓冲区，大图保存时分段校验像素，减少内存分配。原有快捷键和本地 AI 模型保持不变。

**支持应用内更新。** 下次有新版时，打开「设置」，点击「下载并重启安装」。程序优先选择适用于当前版本的覆盖包，显示大小并校验下载内容。仅在没有匹配更新包时才会列出完整包。

## 下载与使用

**从 1.0.0、1.1.0、任一版 1.2.0 或首发 1.3.0 升级**，请先退出软件，将 [1.3.0 覆盖更新包](https://github.com/Moon-NE/ImageQuick-AI/releases/download/v1.3.0/ImageQuickAI-update-v1.0.0-v1.1.0-v1.2.0-to-v1.3.0-win-x64.zip) 内的全部文件直接解压到原 `ImageQuickAI.exe` 所在目录，选择覆盖同名文件。首发 1.3.0 需要手动覆盖这一次。新版设置中会显示「支持应用内更新」。请保留原目录，个人设置和已安装的 CUDA 扩展会继续使用。[下载 1.3.0 源码包](https://github.com/Moon-NE/ImageQuick-AI/releases/download/v1.3.0/ImageQuickAI-source.zip)

下载并完整解压 **Windows x64 便携版**，双击 `ImageQuickAI.exe` 即可打开。主包自带模型、.NET 运行时和 CPU、DirectML 后端，可以离线修图。[下载便携版](https://github.com/Moon-NE/ImageQuick-AI/releases/latest/download/ImageQuickAI-win-x64.zip)

使用 NVIDIA 显卡且希望启用 CUDA 时，可将扩展包中的 `providers` 和 `licenses` 合并到 EXE 所在目录。[下载可选 CUDA 12 扩展](https://github.com/Moon-NE/ImageQuick-AI/releases/download/v1.0.0/ImageQuickAI-CUDA12-win-x64.zip)

| 想做什么 | 在编辑器里怎么做 |
|---|---|
| 筛选一批出图 | 拖入文件夹，按 ← / → 逐张查看，也可以打开缩略图网格。点击右下角可收起或展开底部信息和缩略图。按一次 Delete 会核验文件内容并将当前图片移入回收站。 |
| 擦掉物体、修补背景 | 按 E 涂满物体和阴影，Big-LaMa 会用周围的画面补全选区。可调整笔刷、遮罩扩展和羽化，按住空格对照原图，Ctrl+Z 可撤销。 |
| 给局部打马赛克 | 按 M 涂过要遮挡的区域，可调整马赛克块的大小。另有局部模糊、背景虚化和裁剪。 |
| 留住生成工作流 | 编辑带有生成信息的 PNG 后，按 Ctrl+S 保存并返回浏览模式，或按 Ctrl+Shift+S 另存为 PNG。原有的 `workflow`、`prompt` 和自定义文本会一并保留；重新导入 ComfyUI 时，载入的是生成原图的工作流。 |

下图展示同一张站台插画的局部，左侧是原图，右侧是擦除灯具后由模型补全的背景。

![站台灯具擦除前后对照](docs/station-lamp-before-after.png)

更多操作见[使用说明和快捷键](docs/使用说明.md)。依赖和模型来源见[第三方组件](docs/第三方组件.md)和[模型清单](docs/models.json)。

## 构建

开发前请阅读[架构与验证方法](ARCHITECTURE.md)和[开发约定](AGENTS.md)。使用全新的输出目录进行回归测试，保留已有便携版与个人设置。

在 Windows x64 的 PowerShell 中，从项目根目录运行。首次构建需要网络和足够磁盘空间。脚本把 SDK、NuGet 包和下载缓存保存在项目的 `.build`，模型与原生运行库保存在 `assets`。发布目录可以独立复制到其他电脑。

```powershell
./scripts/build.ps1 -Fetch -Cuda -Pack
```

仅构建主包可省略 `-Cuda`。依赖已准备好时可省略 `-Fetch`。用于编译的 SDK 固定为 10.0.404。发布的 EXE 自包含 WPF 运行时。模型文件 SHA-256、原生 NuGet 包 SHA-256、SDK SHA-512 和 NVIDIA 发布方提供的 wheel SHA-256 在构建流程中校验。

LaMa 的原始 FP32 图有 5 维 MatMul，首轮 DirectML 实测在该运算失败。构建时在固定 batch=1 下改写为等价的 4 维乘法，再把固定输入形状产生的常量提前计算。常规构建使用 `scripts/apply-layout.ps1` 与固定配方复原适配后的 ONNX，最后校验整文件 SHA-256。研究该变换时，可用 Python、onnx 1.18.0 和 onnxruntime 1.24.4 运行 `scripts/adapt-lama.py`。发布应用直接读取验证过的 ONNX。

## 测试

每次功能验证创建随机命名的测试子目录。照片和插画样本来自项目的 samples 目录。以下命令均从项目根目录运行。

```powershell
$app = "./artifacts/ImageQuickAI/ImageQuickAI.exe"
& $app --check "$pwd/evidence/local" CPU DirectML CUDA "$pwd/samples" | Out-Null
& $app --ui-check "$pwd/evidence/window-test" | Out-Null
& $app --probe "$pwd/evidence/this-computer" | Out-Null
```

`--check` 的后端名单可按当前硬件选择，实际模型测试会关闭回退，记录 ORT 算子执行提供程序。同时检查无效设备回退、空闲释放与中途取消。安装 CUDA 后，另用 --probe 检查分配上限回退。`--probe` 按 DXGI 顺序测试各硬件适配器。兼容性报告遇到失败会保留原始错误和已完成的结果。使用 `scripts/verify-png.py <检查结果子目录>` 可独立解压并核验 PNG 生成信息。

`--benchmark 输出目录 图片文件夹 [额外的裁剪预览图]` 通过真实 WPF 窗口切换最多 1001 张图片，记录进程到首帧的时间、工作集、内存和切图延迟。性能测试应指向测试副本。`--quality 输出目录 样图目录 CPU` 单独生成原图、修复和参考对照。

## 源码

| 文件 | 功能 |
|---|---|
| src/Viewer.cs、ViewerFiles.cs、Surface.cs、Editing.cs、Settings.cs | 浏览窗口、像素坐标、裁剪和笔刷交互、设置 |
| src/Gallery.cs、Pixels.cs、Effects.cs | 有界缓存、虚拟化缩略图、差异历史、选区和滤镜 |
| src/ImageStore.cs、Codec.cs、PngInfo.cs、WebContainer.cs、Bmp.cs | 编解码、元数据、安全替换 |
| src/Inference.cs、Worker.cs、AiEdits.cs | 进程隔离、模型校验、会话管理、局部擦除和分割 |
| src/Verification.cs、UiCheck.cs、Quality.cs、Compatibility.cs、Benchmark.cs | 功能、画质、硬件和性能检测 |

