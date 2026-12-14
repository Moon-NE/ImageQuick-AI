# ImageQuick AI

English · [简体中文](README.zh-CN.md) · [Third-party software and model licenses](docs/THIRD_PARTY.md)

ImageQuick AI is a lightweight, offline image viewer and editor for Windows 11. Drop in a folder of ComfyUI renders, use the arrow keys to pick a keeper, and brush out anything that distracts from it. Save the edit as a PNG and you can still drop it back into ComfyUI to recover the original workflow.

I often generate a whole folder of images in ComfyUI and go through them one at a time with the arrow keys. When I find a keeper, I usually just want to brush out a small blemish, save it, and move on to the next image.

After a Windows 11 update, I found that the Photos app sometimes left part of an object behind or a visible mark on the background. I tried other AI editors that did a good job on the repair, but browsing a folder one image at a time felt cumbersome. I used **astra-6.2** to develop ImageQuick AI so I could browse, retouch, and save in the same window. Browsing loads only the viewer components. The AI models load locally when I use an AI tool.

## What's new in [v1.3.0](https://github.com/Moon-NE/ImageQuick-AI/releases/tag/v1.3.0)

I used **Astra 6.3** to rework the architecture for faster browsing and editing. The viewer shares image decoding between preloading and navigation. Background blur reuses its working memory, and saving large PNGs uses smaller buffers to verify the pixels. The shortcuts and local AI models are unchanged.

**In-app updates.** When a new release is available, go to **Settings → Download & restart**. The app shows the size of the smallest compatible update package and verifies the download. It offers the full package only when no compatible update is available.

## Download

**Upgrading from 1.0.0, 1.1.0, either build of 1.2.0 or the first 1.3.0 build?** Close the app and extract the [1.3.0 update ZIP](https://github.com/Moon-NE/ImageQuick-AI/releases/download/v1.3.0/ImageQuickAI-update-v1.0.0-v1.1.0-v1.2.0-to-v1.3.0-win-x64.zip) directly into the folder containing your existing `ImageQuickAI.exe`. Allow files to be replaced. The first 1.3.0 build needs this one manual update. Look for **In-app updates** in Settings to identify the refreshed build. Keep the original folder so your installed CUDA extension stays in place. Your settings are preserved. [Download the 1.3.0 source package](https://github.com/Moon-NE/ImageQuick-AI/releases/download/v1.3.0/ImageQuickAI-source.zip)

[Download the portable app for Windows x64](https://github.com/Moon-NE/ImageQuick-AI/releases/latest/download/ImageQuickAI-win-x64.zip). Extract the whole ZIP, then run `ImageQuickAI.exe`. The app includes both models, the .NET runtime, and CPU and DirectML support.

The first launch uses Simplified Chinese. For English, open the gear icon **设置**, find **界面语言**, choose **English**, and restart the app.

NVIDIA users can also install the optional CUDA 12 add-on. Extract the add-on and merge its `providers` and `licenses` folders into the folder containing the EXE. [Download the CUDA add-on](https://github.com/Moon-NE/ImageQuick-AI/releases/download/v1.0.0/ImageQuickAI-CUDA12-win-x64.zip)

## From a folder of renders to a finished PNG

| Task | How to do it |
|---|---|
| Pick a render | Drop a folder into the window. Browse with **← / →** or use the thumbnail grid. Use the bottom-right toggle to hide or show image details and thumbnails. **Delete** sends the current image to the Recycle Bin after checking that its contents still match the open file. |
| Remove an object | Press **E** and paint over the object and its shadow. Big-LaMa fills the area using the surrounding image. Adjust mask expansion and feathering around edges. Hold **Space** to compare with the original, or press **Ctrl+Z** to try again. |
| Pixelate an area | Press **M**, choose the mosaic block size, and brush over the detail you want to obscure. Local blur, background blur, and crop tools are also available. |
| Keep a ComfyUI workflow | Open a PNG with an embedded workflow, edit it, then save as PNG. **Ctrl+S** saves and returns to browsing. The app preserves the original `workflow`, `prompt`, and other embedded text chunks. Reopening the edited PNG in ComfyUI restores the graph that generated the original image. |

The station lamp on the left was removed with the erase brush. The right panel shows how the model filled in the background around the roof beams.

![Station illustration before and after removing a hanging lamp](docs/station-lamp-before-after.png)

[User guide and shortcuts](docs/USER_GUIDE.md) · [Model sources and checksums](docs/models.json)

## Build from source

See the [architecture and verification guide](ARCHITECTURE.md) and [contributor instructions](AGENTS.md) for the module boundaries, save and inference contracts, and reproducible performance checks.

Run the following from the repository root in PowerShell on Windows x64. The first build downloads the pinned .NET 10 SDK, native libraries, and models.

```powershell
./scripts/build.ps1 -Fetch -Pack
```

Add `-Cuda` to build the optional CUDA package. After the first build, omit `-Fetch` to reuse the local dependencies. The portable app is in `artifacts/ImageQuickAI` and the ZIP files are in `artifacts`.

## Verify a build

```powershell
$app = "./artifacts/ImageQuickAI/ImageQuickAI.exe"
& $app --check "$PWD/evidence/local" CPU DirectML "$PWD/samples" | Out-Null
& $app --ui-check "$PWD/evidence/window-test" | Out-Null
& $app --probe "$PWD/evidence/this-computer" | Out-Null
```

Select the backends available on your machine for `--check`. Each run creates a separate results directory. Run `py scripts/verify-png.py <results-directory>` to independently verify the saved PNG metadata. Third-party notices ship with the portable app. [Component details (中文)](docs/第三方组件.md)
