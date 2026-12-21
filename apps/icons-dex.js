// Erzeugt icons.dex: ein winziges Android-Programm, das App-Symbole als PNG speichert (laeuft per app_process wie scrcpy).
// Ohne Android SDK: die Datei wird hier direkt zusammengesetzt. Aufruf: node icons-dex.js icons.dex
// Entspricht diesem Java:
//   Looper.prepareMainLooper();
//   PackageManager pm = ActivityThread.systemMain().getSystemContext().getPackageManager();
//   for (String p : args) { Drawable d = pm.getApplicationIcon(p); Bitmap b = Bitmap.createBitmap(144, 144, ARGB_8888);
//     Canvas c = new Canvas(b); d.setBounds(0, 0, 144, 144); d.draw(c);
//     FileOutputStream o = new FileOutputStream("/data/local/tmp/phonecast-icons/".concat(p)); b.compress(PNG, 100, o); o.close(); }
//   System.exit(0);
const crypto = require('crypto'), fs = require('fs');
const T = { PM: 'Landroid/content/pm/PackageManager;', AT: 'Landroid/app/ActivityThread;', CI: 'Landroid/app/ContextImpl;', CTX: 'Landroid/content/Context;', L: 'Landroid/os/Looper;',
  D: 'Landroid/graphics/drawable/Drawable;', B: 'Landroid/graphics/Bitmap;', BC: 'Landroid/graphics/Bitmap$Config;', CF: 'Landroid/graphics/Bitmap$CompressFormat;', C: 'Landroid/graphics/Canvas;',
  S: 'Ljava/lang/String;', SA: '[Ljava/lang/String;', O: 'Ljava/lang/Object;', FO: 'Ljava/io/FileOutputStream;', OS: 'Ljava/io/OutputStream;', SY: 'Ljava/lang/System;', ME: 'LIcons;' };
const M = { // Klasse, Name, Rueckgabe, Parameter
  looper: [T.L, 'prepareMainLooper', 'V', []], main: [T.AT, 'systemMain', T.AT, []], ctx: [T.AT, 'getSystemContext', T.CI, []], pm: [T.CTX, 'getPackageManager', T.PM, []],
  icon: [T.PM, 'getApplicationIcon', T.D, [T.S]], bmp: [T.B, 'createBitmap', T.B, ['I', 'I', T.BC]], canvas: [T.C, '<init>', 'V', [T.B]], bounds: [T.D, 'setBounds', 'V', ['I', 'I', 'I', 'I']],
  draw: [T.D, 'draw', 'V', [T.C]], concat: [T.S, 'concat', T.S, [T.S]], fos: [T.FO, '<init>', 'V', [T.S]], comp: [T.B, 'compress', 'Z', [T.CF, 'I', T.OS]], close: [T.FO, 'close', 'V', []],
  exit: [T.SY, 'exit', 'V', ['I']], self: [T.ME, 'main', 'V', [T.SA]] };
const F = { png: [T.CF, 'PNG', T.CF], argb: [T.BC, 'ARGB_8888', T.BC] };
const DIR = '/data/local/tmp/phonecast-icons/';
const shorty = m => [m[2], ...m[3]].map(t => t.length > 1 ? 'L' : t).join('');
const cmp = (a, b) => a < b ? -1 : a > b ? 1 : 0;
const ms = Object.values(M), fsl = Object.values(F);
const types0 = new Set([...Object.values(T), 'V', 'I', 'Z']);
const strings = [...new Set([...types0, ...ms.map(m => m[1]), ...ms.map(shorty), ...fsl.map(f => f[1]), DIR])].sort(cmp);
const sid = s => strings.indexOf(s);
const types = [...types0].sort((a, b) => sid(a) - sid(b)), tid = t => types.indexOf(t);
const pkey = m => m[2] + '(' + m[3].join('') + ')';
const protos = [...new Map(ms.map(m => [pkey(m), m])).values()].sort((a, b) => {
  if (a[2] !== b[2]) return tid(a[2]) - tid(b[2]);
  for (let i = 0; ; i++) { if (i >= a[3].length || i >= b[3].length) return a[3].length - b[3].length; const d = tid(a[3][i]) - tid(b[3][i]); if (d) return d; } });
const pid = m => protos.findIndex(p => pkey(p) === pkey(m));
const methods = [...ms].sort((a, b) => tid(a[0]) - tid(b[0]) || sid(a[1]) - sid(b[1]) || pid(a) - pid(b)), mid = m => methods.indexOf(m);
const fields = [...fsl].sort((a, b) => tid(a[0]) - tid(b[0]) || sid(a[1]) - sid(b[1])), fid = f => fields.indexOf(f);

// ---- Bytecode (12 Register, v11 = args)
const code = [];
const inv = (op, m, r) => code.push((r.length << 12) | ((r[4] || 0) << 8) | op, mid(m), (r[0] || 0) | (r[1] || 0) << 4 | (r[2] || 0) << 8 | (r[3] || 0) << 12);
const ST = 0x71, VI = 0x6e, DI = 0x70, res = r => code.push(r << 8 | 0x0c), c4 = (r, v) => code.push((v << 12) | (r << 8) | 0x12), c16 = (r, v) => code.push(r << 8 | 0x13, v);
inv(ST, M.looper, []); inv(ST, M.main, []); res(0); inv(VI, M.ctx, [0]); res(0); inv(VI, M.pm, [0]); res(0);
c4(1, 0); code.push(8 << 8 | 0x62, fid(F.png)); code.push(9 << 8 | 0x62, fid(F.argb)); c16(7, 144); c4(10, 0); code.push(11 << 12 | 2 << 8 | 0x21);
const loop = code.length; code.push(2 << 12 | 1 << 8 | 0x35, 0);
code.push(3 << 8 | 0x46, 1 << 8 | 11); inv(VI, M.icon, [0, 3]); res(4); inv(ST, M.bmp, [7, 7, 9]); res(5);
code.push(6 << 8 | 0x22, tid(T.C)); inv(DI, M.canvas, [6, 5]); inv(VI, M.bounds, [4, 10, 10, 7, 7]); inv(VI, M.draw, [4, 6]);
code.push(4 << 8 | 0x1a, sid(DIR)); inv(VI, M.concat, [4, 3]); res(3); code.push(4 << 8 | 0x22, tid(T.FO)); inv(DI, M.fos, [4, 3]); c16(6, 100); inv(VI, M.comp, [5, 8, 6, 4]); inv(VI, M.close, [4]);
code.push(1 << 8 | 0xd8, 1 << 8 | 1); code.push(((loop - code.length) & 0xff) << 8 | 0x28);
code[loop + 1] = code.length - loop; inv(ST, M.exit, [10]); code.push(0x0e);

// ---- Datei
const u32 = (...v) => { const b = Buffer.alloc(4 * v.length); v.forEach((x, i) => b.writeUInt32LE(x >>> 0, 4 * i)); return b; }, u16 = (...v) => { const b = Buffer.alloc(2 * v.length); v.forEach((x, i) => b.writeUInt16LE(x & 0xffff, 2 * i)); return b; };
const leb = n => { const o = []; do { let x = n & 127; n >>>= 7; o.push(n ? x | 128 : x); } while (n); return Buffer.from(o); };
let off = 0x70; const at = {}; const sect = (k, n, size) => { at[k] = off; off += n * size; };
sect('str', strings.length, 4); sect('typ', types.length, 4); sect('pro', protos.length, 12); sect('fld', fields.length, 8); sect('met', methods.length, 8); sect('cls', 1, 32);
const dataOff = off; let data = Buffer.alloc(0);
const put = (b, al = 1) => { while ((dataOff + data.length) % al) data = Buffer.concat([data, Buffer.alloc(1)]); const o = dataOff + data.length; data = Buffer.concat([data, b]); return o; };
const tl = {}; let tlFirst = 0, tlN = 0;
for (const p of protos) if (p[3].length) { const k = p[3].join(''); if (!(k in tl)) { tl[k] = put(Buffer.concat([u32(p[3].length), u16(...p[3].map(tid))]), 4); tlFirst = tlFirst || tl[k]; tlN++; } }
const codeOff = put(Buffer.concat([u16(12, 1, 5, 0), u32(0, code.length), u16(...code)]), 4);
const strOff = strings.map(s => put(Buffer.concat([leb(s.length), Buffer.from(s + '\0', 'latin1')])));
const cdOff = put(Buffer.concat([leb(0), leb(0), leb(1), leb(0), leb(mid(M.self)), leb(9), leb(codeOff)]));
const map = [[0, 1, 0], [1, strings.length, at.str], [2, types.length, at.typ], [3, protos.length, at.pro], [4, fields.length, at.fld], [5, methods.length, at.met], [6, 1, at.cls], [0x1001, tlN, tlFirst], [0x2001, 1, codeOff], [0x2002, strings.length, strOff[0]], [0x2000, 1, cdOff]];
while ((dataOff + data.length) % 4) data = Buffer.concat([data, Buffer.alloc(1)]);
const mapOff = dataOff + data.length; map.push([0x1000, 1, mapOff]); map.sort((a, b) => a[2] - b[2]);
put(Buffer.concat([u32(map.length), ...map.map(m => Buffer.concat([u16(m[0], 0), u32(m[1], m[2])]))]), 4);
const ids = Buffer.concat([u32(...strOff), u32(...types.map(sid)), ...protos.map(p => u32(sid(shorty(p)), tid(p[2]), p[3].length ? tl[p[3].join('')] : 0)),
  ...fields.map(f => Buffer.concat([u16(tid(f[0]), tid(f[2])), u32(sid(f[1]))])), ...methods.map(m => Buffer.concat([u16(tid(m[0]), pid(m)), u32(sid(m[1]))])),
  u32(tid(T.ME), 1, tid(T.O), 0, 0xffffffff, 0, cdOff, 0)]);
const size = dataOff + data.length;
const head = Buffer.concat([Buffer.from('dex\n035\0', 'latin1'), Buffer.alloc(24), u32(size, 0x70, 0x12345678, 0, 0, mapOff, strings.length, at.str, types.length, at.typ, protos.length, at.pro, fields.length, at.fld, methods.length, at.met, 1, at.cls, data.length, dataOff)]);
const dex = Buffer.concat([head, ids, data]);
crypto.createHash('sha1').update(dex.subarray(32)).digest().copy(dex, 12);
let a = 1, b = 0; for (const x of dex.subarray(12)) { a = (a + x) % 65521; b = (b + a) % 65521; } dex.writeUInt32LE(((b << 16) | a) >>> 0, 8);
fs.writeFileSync(process.argv[2] || 'icons.dex', dex); console.log(dex.length + ' Bytes');
