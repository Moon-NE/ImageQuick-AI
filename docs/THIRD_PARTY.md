# Third-party software, models and artwork

ImageQuick AI and its original landscape Q icon are published by Moon_NE, © 2026 Moon_NE. The icon is drawn by `scripts/draw-icon.py`. Each third-party component retains its own terms. The full notices shipped with the downloads apply when using or redistributing them.

## Portable Windows application

| Component | Terms and included notices |
|---|---|
| Windows SDK for .NET 10.0.19041.57 | The Windows Runtime projection is used to set the lock screen. The package's license is included in `licenses/microsoft.windows.sdk.net.ref/10.0.19041.57/License.rtf`. [Microsoft package](https://www.nuget.org/packages/Microsoft.Windows.SDK.NET.Ref/10.0.19041.57) |
| .NETCore / WindowsDesktop 10.0.15 and System.Numerics.Tensors 9.0.0 | The actual runtime and Tensors NuGet packages carry MIT texts. Their license files and accompanying third-party notices are under `licenses/<package>/<version>/`. The SDK's Microsoft .NET Library terms and third-party notices are retained separately in `licenses/dotnet-LICENSE.txt` and `licenses/dotnet-ThirdPartyNotices.txt`. Separately licensed Microsoft components remain subject to their respective distribution terms. [Microsoft terms](https://dotnet.microsoft.com/en-us/dotnet_library_license.htm) |
| ONNX Runtime 1.24.4 | The CPU, DirectML and CUDA runtimes and managed binding are MIT-licensed. The distributions include upstream license and dependency notices. See the managed package's Privacy.md for Microsoft's data collection notice. [Upstream](https://github.com/microsoft/onnxruntime) |
| DirectML 1.15.4 | Section 1(a) of Microsoft's DirectML terms permits distribution with qualifying Windows/Xbox applications. The MIT code license is distinct from the binary license. See `licenses/microsoft.ai.directml/`. [Package](https://www.nuget.org/packages/Microsoft.AI.DirectML/1.15.4) |
| Visual C++ Runtime | The msvcp140, vcruntime140 and concrt140 DLLs were extracted from Microsoft's x64 Desktop 14.0.33321.0 AppX. The accompanying runtime terms are in `licenses/Visual-C-Runtime-2015-2022.docx`. Microsoft separately restricts redistribution of individual DLLs to qualifying Visual Studio licensees and designated files. Publisher eligibility and the right to redistribute these AppX-extracted files have not been independently verified. [Microsoft redistribution guidance](https://learn.microsoft.com/en-us/cpp/windows/redistributing-visual-cpp-files) |
| libwebp, libsharpyuv and the Imazen 1.6.1 package | The native libraries carry the libwebp BSD-style terms and patent grant. See `licenses/libwebp.txt` and `licenses/libwebp-PATENTS.txt`. The Imazen NuGet package declares MIT, with its full terms in `licenses/Imazen-MIT.txt`. [libwebp](https://github.com/webmproject/libwebp/tree/v1.6.0) · [Imazen](https://www.nuget.org/packages/Imazen.WebP.NativeRuntime.win-x64/1.6.1) |

## Model weights

**Big-LaMa.** The LaMa code is Apache-2.0 and Carve's FP32 ONNX model card declares Apache-2.0. ImageQuick AI adapted 144 matrix-operation layouts and folded constants for batch size one. There was no retraining. A separate rights-holder grant for redistribution of the original pretrained checkpoint has not been independently verified. The package includes LaMa.txt and LaMa-ONNX.md. [Carve model card](https://huggingface.co/Carve/LaMa-ONNX/tree/c3c0c9e468934d62e79c329e35d82dd09ff8c444) · [Upstream licensing discussion](https://github.com/advimman/lama/issues/365)

**U²-NetP.** U-2-Net code carries Apache-2.0 and rembg code carries MIT. The unchanged ONNX file from the pinned mirror matches the MD5 in rembg's official downloader. No separate license specifically for that ONNX weight file was identified. The package includes U2Net.txt and rembg.txt. [U-2-Net](https://github.com/xuebinqin/U-2-Net) · [Official rembg downloader](https://github.com/danielgatis/rembg/blob/main/rembg/sessions/u2netp.py)

See [models.json](models.json) for pinned sources, file hashes and conversion details.

## Optional CUDA extension

CUDA Runtime 12.8.90, NVRTC 12.8.93, cuBLAS 12.8.4.1, cuFFT 11.3.3.83 and cuDNN 9.10.2.21 are NVIDIA proprietary runtimes. The extension is for private use by ImageQuick AI on compatible NVIDIA hardware. Redistribution is conditional on the listed redistributables, substantial application functionality, applicable downstream terms and NVIDIA's other restrictions. The add-on's `licenses/` directory includes the five original wheel license files, ONNX Runtime notices, and offline copies of the official CUDA 12.8.1 agreement including Attachment A, cuDNN 9.10.2 agreement and acknowledgements. The wheel's older supplement names a 7.x DLL. The version-specific 9.10.2 supplement lists runtime DLLs. Both texts are retained. Precombined local installations place them under `licenses/CUDA/`. [CUDA EULA](https://docs.nvidia.com/cuda/archive/12.8.1/eula/index.html) · [cuDNN EULA](https://docs.nvidia.com/deeplearning/cudnn/backend/v9.10.2/reference/eula.html) · [cuDNN acknowledgements](https://docs.nvidia.com/deeplearning/cudnn/backend/v9.10.2/reference/acknowledgements.html)

## Sample images

The station illustration was generated for this project. The comparison image derives from it. The NASA portrait of Eileen Collins comes from scikit-image v0.24.0, which identifies it as public domain with no known copyright restrictions. [Photo source](https://scikit-image.org/docs/stable/api/skimage.data.html#skimage.data.astronaut)
