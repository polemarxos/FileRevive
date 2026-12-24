<img src="docs/icon.png" width="96" alt="">

# FileRevive

Brings back deleted files on Windows, with a preview before you save them. Free, in English and Greek, light and dark.

**[Download the latest version](https://github.com/polemarxos/FileRevive/releases/latest)**: `FileRevive-Setup-x.y.z.exe` (installer) or `FileRevive-win-x64.zip` (portable). Windows 10 or 11, 64-bit. No .NET needed.

![Found files with a preview](docs/screenshots/1-results.png)

> **Deleted something important?** Stop using that drive now, every new file may land on top of the old one. Use the portable version from a USB stick, and save what you find to another drive.

## How to get files back

1. Choose the drive the files were on.
2. **Quick search** reads the drive's own lists and keeps names and folders. It takes from seconds to a few minutes.
3. Nothing there? **Deep search** goes through the whole drive and also recognises files by their contents.
4. Click a file to see it, tick the ones you want and press **Recover...**. FileRevive refuses to save on the drive it searches.

The *Condition* column tells you what to expect: whether other files use the place of this one, whether its contents fit its type, and whether an SSD has erased it.

## How it finds them

| Method | What it gives |
|---|---|
| Lists of files (NTFS, FAT12/16/32, exFAT) | deleted files with names, folders and dates |
| Emptied Recycle Bin | the original names and folders of its files |
| NTFS change journal | what was deleted and when, also when the file itself is gone |
| Windows snapshots | complete files from restore points |
| Contents (file carving) | more than 30 formats in the free space; photos are named by the date they were taken |
| Old lists and lost partitions | files with their names from before a quick format |

These are the methods of digital forensics. FileRevive only ever reads the drive it searches, and every saved file is listed with its SHA-256 in a CSV.

## Preview

Pictures (also WebP, SVG, HEIC and camera raw), video and sound with Play, the first page of a PDF, the text of Office documents and the contents of a zip. A damaged picture shows the part that is left. Everything is read straight from the disk without temporary files, so the preview cannot overwrite what is still to be found.

![Preview of a video](docs/screenshots/2-video.png)

## Deletion history

What was deleted from the drive, when, and whether it can still come back.

![Deletion history](docs/screenshots/3-history.png)

## Disk copy

For a disk that is failing: copy it once, then search the copy as often as you like.

![Disk copy](docs/screenshots/4-disk-copy.png)

1. **Disk copy** → choose the drive or the whole disk → **Choose where and start**. The `.img` file is as large as the whole disk and must go to another one.
2. Places that cannot be read are tried piece by piece and become zeros. At the end you get the SHA-256 of the copy.
3. **Recover files** → **Open a disk copy...** → choose the `.img` and search it like a drive.

FileRevive does not write a copy back to a disk.

## What it cannot do

- Bring back data that was overwritten.
- Bring back data that an SSD erased after the deletion (TRIM). On an SSD this often happens within minutes, so there the snapshots and the Recycle Bin are the best chance.
- Read a locked BitLocker drive. Unlock it and search its drive letter, not the whole disk.

FileRevive needs administrator rights, because Windows lets only administrators read a disk directly.

![Dark theme](docs/screenshots/5-dark.png)

## Build

VB.NET, .NET 10 SDK:

```
dotnet test tests/FileRevive.Tests
dotnet publish FileRevive -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

`tests/images` holds small disk images with deleted files, made by `tests/make_images.py` and `tests/make_demo.py`. Every version is also tested on a real NTFS drive in Windows before it is published. The names and pictures in the screenshots are invented.

Pictures are drawn with [SkiaSharp](https://github.com/mono/SkiaSharp) and [Svg.Skia](https://github.com/wieslawsoltes/Svg.Skia) (MIT); video, sound, HEIC and PDF use the codecs of Windows.

## Licence

MIT, see [LICENSE](LICENSE).
