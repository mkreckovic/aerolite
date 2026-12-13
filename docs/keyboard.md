# Keyboard lighting

The AERO 15 XD's keyboard is one USB device, `1044:7A3F`, with four HID interfaces (usage pages FF00, FF01, FF02, FF89). Firmware 11.3.0 was read from it. The same device delivers the keystrokes, so a bad command can freeze typing until a reboot (reported for a related model in AeroCtl issue #14). AeroLite therefore sends only the commands below.

## Protocol

- **Interface:** `MI_03`, usage page FF01, usage 1. 9-byte feature reports; 65-byte input and output reports.
- **Command frame:** 9 bytes. Byte 1 is the command; byte 8 is `0xFF` minus the sum of bytes 0–7.
- **Commands used:**

| Command | Code | Use |
| --- | --- | --- |
| `GetFirmwareVersion` | 0x80 | read |
| `GetEffect` | 0x88 | read effect, speed, brightness, colour, direction |
| `GetImage` | 0x92 | read one custom image slot |
| `GetKeyMatrix` | 0x8D | read which key sits at which image position |
| `SetEffect` | 0x08 | effect type, speed 1–10, brightness 0–50, palette colour 0–8, direction |
| `SetImage` | 0x12 | followed by eight 64-byte output reports with one slot's image |

- **Never sent:** `SetKeyMatrix` 0x0D (remaps keys), `Reset` 0x13, macro commands.
- **Effects:** built-in effects 1–13, custom slots 51–55. Palette colours: 0 black, 1 red, 2 green, 3 yellow, 4 blue, 5 orange, 6 purple, 7 white, 8 random.
- **Colour:** Control Center offers no colour for effects 3, 8, 9 and 10, because they bring their own. It offers a speed for the static effect only with colour 8. The app does the same.
- **Speed:** a higher value is slower. The app shows it the other way round, 10 being fastest.
- **Backlight hotkey:** Fn+Space changes the brightness in the keyboard itself (0, 25, 50) and reports the new level on usage page FF02 as `04 01 <level> 00`. No command has to be sent.

## Images

- Five slots in the keyboard's permanent memory, 128 entries each: a zero byte, then red, green, blue. 101 entries belong to real keys; `KeyboardLayout` lists them with their positions on the keyboard.
- AeroLite writes its themes to slot 1 and leaves slot 0, where the factory or Control Center scheme usually is, alone.
- **A custom effect shows the image that was read or sent last,** whatever slot number the effect carries. Reading an empty slot turns the keyboard dark. Anything that reads slots must end by reading the slot that should be visible.
- **Writing:** `SetImage` with the slot, the eight output reports, then `SetEffect` with that slot's custom effect. The keyboard stores the image some seconds later: a read within about a second returned the old contents and discarded the new image, a read after 12 seconds returned the new one. AeroLite waits 15 seconds. Of two writes two seconds apart, the second is the one stored.
- How many writes the keyboard's memory endures is not known, so the app writes only when the user applies a theme or saves the one on the keyboard. Looking through the gallery writes nothing.

## Colours

The keys do not show the values they are sent. The green LEDs are much weaker than red and blue: `FF FF FF` looks pink, and about `46 EE 5A` looks white. Control Center sends colours unconverted; only its seven preset buttons are tuned (for example orange `FF FF 00`, white `22 EE 55`).

`KeyboardColor` converts between the colour picked on screen and the value sent:

- **Anchors:** 14 hues matched by eye against the same colours on the laptop screen, at keyboard brightness 10 of 50, in several rounds of test images written to the keyboard. Red, green and blue are the single LEDs. Examples: orange `DC FF 00`, yellow `42 FF 00`, cyan `00 FF 4E`, purple `23 00 FF`, pink `FF 00 64`, white `46 EE 5A`.
- **Between anchors** the conversion follows a curve in linear light; a straight line between the values was visibly off for red-orange and crimson.
- **Paler colours** are a mix with white in linear light, with the hue first scaled to its level in the white.
- **Gamma:** screen values are converted to light with an exponent of 2.0, which fits the matches better than 2.2.
- **Dark colours** are sent as the full colour times its HSV value to the power of 2.8, so 60 % on screen becomes 24 % of the light and 35 % becomes 5 %. The exponent was matched by eye at keyboard brightness 10 of 50. Four rows with exponents 2.0, 2.4, 2.8 and 3.2 showed white, red and blue at full, 60 and 35 %. The 2.8 row was chosen for all three colours.
- **Very dark colours shift:** at brightness 10 of 50 the darkest whites looked slightly red, probably because the controller has only a few steps left. The editor therefore stops at 25 %, and the built-in themes stay above 45 %.
- The reverse direction (keyboard value to screen colour, for showing a scheme read from the keyboard) searches for the screen colour that converts to the value.
- Not checked: brightness levels other than 10 of 50. Matching depends on the screen and on Night light being off.
