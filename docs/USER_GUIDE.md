# ImageQuick AI user guide

[Project homepage](../README.md) · [简体中文](使用说明.md)

## Open a folder and review images

Extract the portable ZIP, then open `ImageQuickAI.exe`. To switch the interface to English on first launch, open the gear icon (**设置**), select **English** under **界面语言**, and restart.

Drag a folder or one of its images into the window. Press the arrow keys to browse the folder, or open the thumbnail grid. The viewer supports PNG, JPEG, static WebP, BMP, and TIFF. Scroll to zoom around the pointer. In the viewer, double-click anywhere on the image with the left mouse button to fit it to the window and center it again. Use **100%** to inspect individual pixels. Use the bottom-right toggle to hide or show image details and thumbnails. Press **Delete** once to send the current image to the Recycle Bin and discard its unsaved edits.

## Repair or obscure a detail

- **Object removal (E).** Paint over the object and its shadow. With any mask brush, hold **Ctrl** and scroll up to widen the brush or down to narrow it (4 pixels per wheel notch). **[** and **]** also adjust the diameter. Mask expansion can cover a thin outline, and feathering softens the transition at the boundary. To paint several regions before running the model, turn off automatic application on mouse release and apply the mask when ready.
- **Mosaic (M) and local blur (B).** Choose a block size or blur strength, then paint over the area. Mosaic block sizes are measured in source-image pixels.
- **Background blur (G).** The app detects the foreground. Show the mask and brush in any missed parts of the subject, or remove areas the model selected by mistake. Adjust the blur strength and apply.
- **Crop (C).** Drag the corner handles or move the crop from its center. Use a preset aspect ratio or enter a pixel size. Press **R** to rotate clockwise by 90 degrees.
- **Compare and revise.** Hold **Space** to see the image as it looked when opened. Press **Ctrl+Z** to undo or **Ctrl+Y** to redo.

## Save a PNG for reuse in ComfyUI

Press **Ctrl+S** to overwrite the current file and return to browsing, or **Ctrl+Shift+S** to save a copy. Choose PNG when you want to keep a PNG's embedded generation data. The encoder preserves its original text chunks, including compressed text, and verifies the saved pixels and metadata before replacing the file. Dropping the edited PNG into ComfyUI loads the original graph. Cropping and brush strokes affect the saved pixels and are not added as graph nodes.

Settings include backups on overwrite and automatic saving when switching images. JPEG and lossy WebP are re-encoded at the selected quality. When editing a multi-frame file, save the current frame to a new file.

## Local AI processing

The portable app includes the Big-LaMa object-removal model and the U²-NetP foreground model. In Auto mode the app tries CUDA when the add-on is installed, followed by DirectML and CPU as available. The model loads on first use and can be released from Settings or after an idle timeout. Settings shows the backend used and the most recent inference time.

To use the app as a default viewer, register it as a candidate in Settings, then use Windows Default Apps to choose the file associations.
