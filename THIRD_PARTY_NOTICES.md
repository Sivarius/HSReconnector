# Third-party notices

## haoruan/HDT-Reconnector — Apache License 2.0
https://github.com/haoruan/HDT-Reconnector

The original HDT plugin this tool reimplements standalone. Derived elements:
- `Native/Iphlpapi.cs` struct layouts and marshaling approach (MIB_TCPROW,
  MIB_TCPROW_OWNER_MODULE, GetExtendedTcpTable, SetTcpEntry).
- The reconnect algorithm: find the match-server ESTAB row owned by the game
  process and cut it with MIB_TCP_STATE_DELETE_TCB; the 20 s reconnect timeout.
- Offset-based log tail polling (`LogHanlder/LogReader.cs`).

Licensed under the Apache License, Version 2.0 — the full text is in LICENSE.

## testd1111/HS-Reconnector — MIT License
https://github.com/testd1111/HS-Reconnector

A standalone WPF analog, used as a reference for: overlay window exstyles
(WS_EX_NOACTIVATE handling), install-directory discovery order (process →
registry → common paths), tray icon controller structure.

MIT License:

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
