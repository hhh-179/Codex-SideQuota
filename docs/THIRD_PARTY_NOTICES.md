# Third-Party Notices

## rannist/balance-dsh

- Repository: https://github.com/rannist/balance-dsh
- Version inspected: 2.4.9 (`master`)
- License: MIT
- Copyright: Copyright (c) 2026 Rannist

This project is an independent Windows desktop widget. It does not include or load the
`balance-dsh` plugin. The following parts were referenced or adapted:

1. **Visual design** — the new sidebar balance row in `lib/client.js`: two-line meta
   ("今日 ¥x" / "空闲|高峰 剩 …"), the 24-hour peak/off-peak timeline with a current-time
   pointer, and the right-hand balance pill. Sizes and colors were measured from the
   reference screenshot and the CSS in `lib/client.js`.
2. **Peak / off-peak schedule** — the Beijing-time rules in `currentPeriod`, `periodSpan`,
   `formatRemain` and `buildTimeline`: weekdays 09:00–12:00 and 14:00–18:00 are peak;
   all other times, weekends and Chinese statutory holidays are off-peak; make-up working
   weekends remain off-peak. Reimplemented in C# in `src/QuotaSchedule.cs`.
3. **Holiday data** — the 2026 and 2027 `CN_CALENDAR` entries from `lib/client.js`,
   reduced to the holiday dates needed by this widget.
4. **Balance pill behavior** — healthy / low / depleted colors and the >=1000 rounding and
   long-amount font-size fallback from `lib/client.js`.

The official DeepSeek balance and platform billing access, Windows tray icon, Codex docking,
right-click menu, and credential storage are from the earlier local v1.x widget, not from
balance-dsh.

### MIT License

```
MIT License

Copyright (c) 2026 Rannist

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
