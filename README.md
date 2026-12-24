<img src="docs/icon.png" width="96" alt="">

# FileRevive

Recovers deleted files on Windows, in Greek and English. VB.NET (.NET 10), light and dark theme. Windows 10 or 11, 64-bit; runs as administrator, because it reads disks directly. It only reads the drive that is searched.

| Method | What it gives |
|---|---|
| List of files (NTFS, FAT12/16/32, exFAT) | deleted files with names, folders and dates |
| Emptied Recycle Bin | the original names and folders of its files |
| NTFS change journal | what was deleted and when, also when the file is gone |
| Windows snapshots | complete files from restore points |
| Contents (file carving) | over 30 formats in the free space, stepping over places other files use; photos are named by the date taken |
| Old lists of files and partitions | files with names from before a quick format |
| Disk copy | an image of a whole disk with its SHA-256, reading around bad sectors |

The preview on the right shows pictures (also WebP, SVG, HEIC and camera raw), plays video and sound, and shows the first page of a PDF, the text of Office documents and the contents of a zip. It reads straight from the disk and never makes temporary files, so it cannot overwrite what is still to be found.

Every file is checked before it is listed: whether other files use its place, whether its contents fit its type, and whether an SSD has erased it. Saved files come with a CSV list of their SHA-256.

**What it cannot do:** bring back data that was overwritten or that an SSD erased after the deletion (TRIM). BitLocker: search the unlocked drive letter, not the whole disk.

## Build

```
dotnet test tests/FileRevive.Tests
dotnet publish FileRevive -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

`tests/images` holds small disk images with deleted files; `tests/make_images.py` makes them (Linux, needs ntfs-3g, mtools and exfat-fuse).

Pictures are drawn with [SkiaSharp](https://github.com/mono/SkiaSharp) and [Svg.Skia](https://github.com/wieslawsoltes/Svg.Skia) (MIT); video, sound, HEIC and PDF use the codecs of Windows.

## Licence

MIT, see [LICENSE](LICENSE).
