# mb_EnhancedLrc

A lyrics panel plugin for [MusicBee](https://getmusicbee.com/) that adds support for **enhanced LRC** (word-by-word lyrics), which MusicBee's built-in lyrics panel doesn't support. It docks into the MusicBee layout, so it can replace the default lyrics panel.

<img width="297" height="650" alt="image" src="https://github.com/user-attachments/assets/6259d7d7-ec28-4465-940a-8dd61128e969" /><img width="304" height="648" alt="image" src="https://github.com/user-attachments/assets/14c8919b-7567-4346-9c8c-a6602aa45e0f" /><img width="297" height="269" alt="image" src="https://github.com/user-attachments/assets/e19e0865-56ec-4101-9127-f25bd11f4721" />




## Features

- **Enhanced LRC**: words fill in as they are sung, including syllable-level timing
- **Normal LRC**: the whole line lights up at once, so you can tell the two formats apart
- **Plain text lyrics**: shown static and scrollable when a song has no timestamps
- **Duet support**: lines tagged `v1:` are left-aligned and `v2:` right-aligned, each with its own highlight color
- **Overlapping voices**: when two voices sing at the same time, both stay lit
- **Click a line to jump** the song to that point
- **Smooth auto-scrolling**, with word wrapping to fit the panel width
- **Scroll with the mouse wheel** to browse the lyrics; the view glides back to the current line after a few seconds
- **Customizable colors**: set the highlight color and the per-voice colors with a hex code or a color picker
- **Follows your MusicBee skin** for the background and text colors

## Where lyrics come from

The plugin looks for lyrics in this order and uses the first one that has timestamps:

1. A `.lrc` file with the **same name as the song**, in the same folder (`song.mp3` and `song.lrc`)
2. Lyrics stored in the file's tags
3. Lyrics downloaded by MusicBee

If none of them has timestamps, the first plain-text lyrics found are shown instead.

## Supported formats

**Enhanced LRC** (each word has a start and end time):

```
[00:14.00]v1:<00:14.455>No<00:14.875><00:14.875>ma<00:15.197> <00:15.197>tter<00:15.615>
```

**Normal LRC** (one timestamp per line):

```
[00:14.00]No matter how it ends
[00:16.00]No matter how it starts
```

Voice tags (`v1:`, `v2:`, ...) are optional. Left and right alignment only apply when a song contains at least two different voices.

## Installation

1. Download `mb_EnhancedLrc.dll` from the [Releases](https://github.com/UjanRoy/mb_EnhancedLrc/releases/) page.
2. Close MusicBee and copy the DLL into MusicBee's `Plugins` folder.
3. Open MusicBee's panel arrangement, select the lyrics panel area, and switch it to **Enhanced LRC**.

## Controls

| Action | Result |
| --- | --- |
| Mouse wheel over the panel | Scroll the lyrics |
| Ctrl + mouse wheel | Change the font size |
| Left-click a line | Jump to that line in the song |
| Right-click | Open the color menu |

The right-click menu lets you choose the highlight color, set it by hex code (for example `#FF66AA`), set the colors for voice 1 and voice 2, and reset them.

## Building from source

1. Open `mb_EnhancedLrc.sln` in Visual Studio.
2. Make sure the project targets **.NET Framework 4.8** and has references to `System.Windows.Forms` and `System.Drawing`.
3. Set the platform target to **x86** and build in **Release** mode.
4. The output file `mb_EnhancedLrc.dll` must keep the `mb_` prefix so MusicBee loads it.

## Credits

The plugin interface file `MusicBeeInterface.cs` comes from the official [MusicBee API](https://getmusicbee.com/help/api/) developer download.

## License

[MIT](LICENSE.txt)
