# ImageQuick AI 架构与验证

## 产品边界

Windows 11 x64 单窗口看图、筛选、局部编辑和保存。用户常从 ComfyUI 输出目录连续翻图，在同一窗口修复后将 PNG 拖回 ComfyUI。工作流描述生成原图的过程，后续编辑没有生成新节点。默认浏览不需要网络、外部服务、数据库或推理进程。设置窗口会检查 GitHub 正式版，启动检查默认关闭。

## 模块与数据流

| 入口 | 职责和交接点 |
| --- | --- |
| `src/Program.cs` | STA 入口、WPF 软件绘制和命令行模式。面向用户的主窗口与 `--worker` 是同一程序的不同进程。 |
| `Viewer.cs`、`Ui.cs`、`WindowFrame.cs` | 工具栏、快捷键、窗口、状态、虚拟化缩略图。窗口主题和右键菜单样式在两份 XAML 资源中。 |
| `ViewerFiles.cs`、`Gallery.cs` | 文件列表、自然排序、预加载、打开、切换、保存、回收和关闭。导航经 Leave 处理未保存内容，成功解码后才切换文档。排序找不到当前路径时保留原列表。 |
| `Surface.cs`、`Editing.cs` | 图像与窗口坐标转换、缩放、笔刷、遮罩、裁剪、待应用的校正角度。全分辨率结果写入历史，缩小预览仅用于显示。 |
| `Pixels.cs`、`Effects.cs` | 冻结的 BGRA32/RGBA64、原始 Picture、可撤销 Document、差异块、几何变换和滤镜。局部操作保存差异区域，几何操作引用前后图。历史超预算时至少保留最新一步。 |
| `ImageStore.cs`、`Codec.cs`、`PngInfo.cs`、`GrayPng.cs`、`Bmp.cs`、`WebContainer.cs` | 提交、编解码与分类校验。WIC 处理常见格式，BMP V5 显式声明 alpha，无损 WebP 保留透明像素 RGB，灰度 PNG 保留原色彩模型。 |
| `AiEdits.cs`、`Inference.cs`、`Worker.cs` | 图像裁取、缩放和遮罩合成，父进程调度和子进程模型会话。设备和显存诊断见 Settings、Compatibility 与 GpuMemory。 |
| `Options.cs`、`Settings.cs`、`Updates.cs`、`UpdateInstall.cs` | 用户配置、错误恢复和更新检查。成功的自动检查缓存 10 分钟，手动刷新跳过缓存，进行中的请求合并。用户确认后在应用内下载、校验、安装和重启。 |
| `PreviewMenu.cs`、`PreviewShell.cs`、`ResizePreview.cs`、`Registration.cs` | 复制、缩放副本、资源管理器、打开方式、背景和当前用户默认应用候选。系统关联由用户选择。 |
| `scripts/`、`docs/`、`samples/`、`notices/` | 固定依赖与模型配方、说明、对照样本及许可。开发缓存放在 .build，原生运行库和模型在 assets，构建输出在 artifacts，测试记录在 evidence。 |

## 关键约束

**浏览。** 缓存以规范路径、文件大小和修改时间为键，缩略图另含尺寸。两个独立 LRU 有各自的字节预算与解码并发限制。同一键共享已开始的解码，取消单个等待者不影响其他人。WIC 已启动的解码可以完成。保存和回收按路径失效，过期任务不能回填。文件时间和大小不是内容证明，写入及回收前另校验 SHA-256。

**编辑。** 只有 UI 线程可以提交文档。切图、保存和关闭互斥，离开文档时仅内部保存路径可在切换期间写入。推理和变换使用取消令牌和操作序号。预览单独防抖，切图或工具变化后停止。模糊每次操作独占一个工作缓冲区，各颜色通道顺序复用。三次水平与垂直滑窗近似高斯，保持每列的求和顺序。高位深与 alpha 必须单独验证。

**保存。** Document 维护上一次成功落盘的指纹与文件长度。撤销重做只改变内容版本。原图保持可比较。相同格式的未修改副本按字节复制。其他保存走编码器。同目录临时文件先刷盘、解码和校验，再按目标是否存在执行无覆盖移动或带可选备份的替换。已存在文件在核对摘要至替换期间拒绝普通写入，共享删除以便 Windows 替换。此机制不承诺跨程序的目录重命名互斥。另存的新文档直接使用校验快照。JPEG 与有损 WebP 重编码会变化，多帧、特殊色彩或后缀不匹配的源图应另存。

**推理。** 父进程用信号量串行化请求，按后端和设备复用子进程。标准输入传布尔任务类型、模型路径、SHA-256、固定长度 RGB 及可选遮罩。输出先传成功标志，再传诊断与像素或错误。LaMa 输入 512² 和单通道遮罩，U²-NetP 输入 320²，可追加局部识别和亮度细化。详见 [模型清单](docs/models.json)。切换模型时校验文件并重建会话，自动模式按 CUDA、DirectML、CPU 顺序尝试。GPU 单次上限 3 分钟，显存分配失败可直接回退 CPU，失败设备按模型短暂避让。空闲计时器在推理结束后单次启动，与请求共用信号量。进程隔离用于回收资源，不构成不可信模型的安全沙箱。

**配置。** `%LOCALAPPDATA%\ImageQuickAI\settings.json` 使用 JSON。枚举按数值持久化，后端依次为 Auto、CUDA、DirectML、CPU，排序依次为名称、修改时间、大小。保留未知字段。首次启动缺少文件时使用默认值。读入失败时提示，下一次保存把仍存在的原文件备份为 `settings.json.<随机值>.bak`。测试只使用临时目录。

## 应用内更新协议

- 只查固定仓库的最新正式版，版本按数字比较。沿用 `ImageQuickAI-update-v1.2.0-v1.3.0-to-v1.4.0-win-x64.zip` 这类文件名。精确匹配起点和终点，在已上传且具有 SHA-256 和有效大小的包中优先选择最小兼容覆盖包。缺少兼容包时明确显示完整包。禁止校验失败后自动改下其他包。
- 使用固定仓库 HTTPS 地址流式下载，校验 GitHub 资产摘要和字节数。摘要不能代替发布者签名。更新目录在程序目录下，覆盖包相对 EXE，完整包带 ImageQuickAI 顶层目录。限制包大小、解压大小、文件数量及允许的路径。更改分发结构时同步验证旧版本安装器可接受新包。
- 当前版本的辅助进程在独立目录运行。覆盖包未改动的运行库可使用硬链接，无法创建时复制。辅助进程校验来源进程、归档和主程序版本，准备好后等待主窗口保存设置、确认离开文档并正常退出。关闭设置或取消时放弃未提交的安装。程序退出后逐文件备份和替换，启动新版并尝试恢复当前图片。失败时按相反顺序回退，回退不完整时保留备份。此过程不保证断电时的原子性。
- 每次发布都用隔离的旧版本测试升级，检查错误摘要、受保护目录、取消、锁定、回退和重启。自动升级要求目标版本更高，同版本修订需要手动覆盖一次。

## 验证命令

在 Windows x64、PowerShell 7 下从仓库根目录执行。首次使用 `./scripts/build.ps1 -Fetch` 准备 .NET 10.0.404、模型和运行库。需要可选 CUDA 时加 `-Cuda`。模型变换与许可约束见 [中文 README](README.zh-CN.md) 和 [第三方说明](docs/第三方组件.md)。

```powershell
$out = ".build/local-check/ImageQuickAI"
./scripts/build.ps1 -Destination $out
$app = "$out/ImageQuickAI.exe"
& $app --check "$PWD/evidence/local" CPU DirectML "$PWD/samples" | Out-Null
& $app --ui-check "$PWD/evidence/window-test" | Out-Null
& $app --probe "$PWD/evidence/this-computer" | Out-Null
& $app --benchmark "$PWD/evidence/speed" "<测试图库目录>" | Out-Null
pwsh -NoProfile -File scripts/measure-core.ps1 -ApplicationPath $out
py scripts/verify-png.py "<本次 checks.txt 所在目录>"
./scripts/package.ps1 -ApplicationPath $out -OutputDirectory artifacts/local-check
py scripts/inspect-packages.py evidence/local-package.json $out --artifacts artifacts/local-check --portable-only
```

- 每条命令检查退出码及报告。按实际设备选择后端，CUDA 需要扩展。原生推理检查关闭回退并验证对应算子。传入样图目录时另用 CPU 执行六组画质对照。跨后端像素对比可用 `scripts/compare-providers.py`，需要 NumPy 和 Pillow。PNG 与 ZIP 独立校验只需 Python 3.11+ 标准库。
- 窗口自检使用生成图片，含发送至回收站的测试副本。剪贴板专项 `--preview-clipboard-check` 会替换系统剪贴板，仅在允许时运行。常规自检不修改锁屏、桌面、默认打开方式或真实设置。
- 基准通过真实窗口浏览最多 1001 张图。选择独立的测试图库，记录分辨率、压缩特征、系统负载和缓存状态。核心测量用 PowerShell 7.6+ 的独立进程载入每份 DLL，预热一次后取五次中位数，报告累计托管分配而非峰值内存。
- 仅在干净的构建目录打包。便携主包排除 CUDA 和本机测试文件。用 `-Source` 生成源码包，`-UpdateFrom` 只接受旧版完整主包的干净解压目录。增量包不移除旧文件，基线与目标不兼容时用完整包。
- 回滚时退出程序，使用原完整目录或已验证的旧版 ZIP，在需要时恢复设置备份。本次未迁移配置、模型或数据库。已覆盖的用户图片需要原图备份，程序回滚无法恢复图片。
