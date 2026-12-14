# ImageQuick AI user guide

[Project homepage](../README.md) · [简体中文](使用说明.md)

To upgrade from 1.0.0, 1.1.0, 1.2.0 or the first 1.3.0 build, close the app and extract the contents of the 1.3.0 update ZIP into the folder containing the existing `ImageQuickAI.exe`. Allow overwriting and keep the original folder. Your settings and any installed CUDA extension are preserved. Open **Settings** to confirm version 1.3.0.

## Open a folder and review images

Extract the portable ZIP, then open `ImageQuickAI.exe`. To switch the interface to English on first launch, open the gear icon (**设置**), select **English** under **界面语言**, and restart.

Drag a folder or one of its images into the window. Press the arrow keys to browse the folder, or open the thumbnail grid. The viewer supports PNG, JPEG, static WebP, BMP, and TIFF. Scroll to zoom around the pointer. In the viewer, double-click anywhere on the image with the left mouse button to fit it to the window and center it again. Use **100%** to inspect individual pixels. Use the bottom-right toggle to hide or show image details and thumbnails. Press **Delete** once to send the current image to the Recycle Bin and discard its unsaved edits. If another program changed the file, reopen it to confirm its contents before deleting.

Right-click the preview to copy, edit, recycle, save as, or open the file in another app. **Ctrl+C** copies the full-resolution image for pasting into a chat or document. **Ctrl+Shift+C** copies its full file path. Press **Ctrl+S** in an unchanged preview to save a copy. After editing, **Ctrl+S** saves the current file.

Choose **Resize image** to enter pixel dimensions and save a resized copy. The aspect ratio is linked by default. **Set as** applies the current image to the lock screen (**Ctrl+L**) or desktop background (**Ctrl+B**).

## Repair or obscure a detail

Select **AI repair** or **Crop** beside **Edit** to open either tool directly. Drag the ImageQuick AI name or an empty part of the top bar to move the window. Double-click the same area to maximize or restore it.

- **Object removal (E).** Paint over the object and its shadow. With any mask brush, hold **Ctrl** and scroll up to widen the brush or down to narrow it (4 pixels per wheel notch). **[** and **]** also adjust the diameter. Mask expansion can cover a thin outline, and feathering softens the transition at the boundary. To paint several regions before running the model, turn off automatic application on mouse release and apply the mask when ready.
- **Mosaic (M) and local blur (B).** Choose a block size or blur strength, then paint over the area. Mosaic block sizes are measured in source-image pixels.
- **Background blur (G).** The app detects the foreground. Show the mask and brush in any missed parts of the subject, or remove areas the model selected by mistake. Adjust the blur strength and apply.
- **Crop (C).** Drag any corner or edge midpoint to resize, or drag inside the crop to move it. A hint appears beside the pointer when the crop is within 2% of a common aspect ratio. Choose a preset or enter a pixel size for precise framing. Click **Save** or press **Ctrl+S** to save the crop and straightening angle together. Choose **Apply crop** to continue editing before saving.
- **Compare and revise.** Hold **Space** to see the image as it looked when opened. Press **Ctrl+Z** to undo or **Ctrl+Y** to redo.

## Save a PNG for reuse in ComfyUI

After editing, press **Ctrl+S** to overwrite the current file and return to browsing, or **Ctrl+Shift+S** to save a copy. Choose PNG when you want to keep a PNG's embedded generation data. The encoder preserves its original text chunks, including compressed text, and verifies the saved pixels and metadata before replacing the file. Dropping the edited PNG into ComfyUI loads the original graph. Cropping and brush strokes affect the saved pixels and are not added as graph nodes.

An unchanged same-format copy preserves the complete original file. Settings include backups on overwrite and automatic saving when switching images. JPEG and lossy WebP are re-encoded at the selected quality. When editing a multi-frame file, save the current frame to a new file.

Settings live in %LOCALAPPDATA%\ImageQuickAI\settings.json. If the app cannot read the file, it opens with defaults and backs up the existing file the next time you save settings. If a write fails, changes apply only to this session.

## Software updates

Look for **In-app updates** next to the version in Settings. The first 1.3.0 build has the same version number and needs one manual update. Future releases with a higher version number can be installed in the app.

1. Check the version, package type and size in **Settings**. The smallest compatible update is selected first. If none matches, the full package is identified explicitly. Close other copies running from the same folder and make sure the folder is writable.
2. Select **Download & restart**. Cancel or close Settings during download or verification to stop. The app checks the size, SHA-256 digest, archive paths and target version before installation.
3. Pending edits and crops follow your normal save preferences. Cancelling the save prompt or a failed save stops installation. After the update, ImageQuick AI restarts and reopens the current image if available.

Opening Settings checks GitHub. Automatic checks reuse a successful result for ten minutes. Select **Check for updates** to refresh immediately. **Check for updates at startup** only displays a notification. Retry failed downloads in Settings. If file replacement fails, the installer attempts to restore the previous version. If recovery fails, keep the indicated backup folder, close the app and restore from the portable package.

## Local AI processing

The portable app includes the Big-LaMa object-removal model and the U²-NetP foreground model. In Auto mode the app tries CUDA when the add-on is installed, followed by DirectML and CPU as available. The model loads on first use and can be released from Settings or after an idle timeout. Settings shows the backend used and the most recent inference time.

To use the app as a default viewer, register it as a candidate in Settings, then use Windows Default Apps to choose the file associations.
