// SignBuilder sign renderer.
//
// Builds a sign face from a JSON design. All dimensions in a design are inches (as in the MUTCD
// and the FHWA Standard Sign Builder book); they are converted to pixels at render time. The same
// file is meant to back the in-game editor preview, so the editor and the baked in-world texture
// always agree.
//
// The game calls window.hsRender(design, pixelsPerInch) via View.ExecuteScript. The sign is laid
// out at the top-left of the page on a transparent background; the C# side measures its pixel
// bounding box to learn the physical size, so no data needs to flow back to C#.
//
// Roadgeek 2014 fonts are normalized to a cap height of 1000 units in a 1750-unit em, so a CSS
// font-size of 1.75 x the letter height gives exact MUTCD capital heights.

(function () {
  "use strict";

  // Everything country-specific (fonts, colors, route plates, arrows, defaults, units) comes from a theme
  // (Themes/<id>/theme.json). Themes are registered by the editor, or travel inside the design as "_theme".
  var THEMES = {};
  var T = null; // theme of the sign being rendered
  var DEFAULTS = null;
  var BASE_DEFAULTS = {
    font: "", border: 2, cornerRadius: 12, textHeight: 16, shieldHeight: 36, arrowHeight: 24,
    lineGap: 0.75, // x tallest legend in the block
    margin: 0.75, // x tallest legend on the sign
    itemGap: 0.6, // horizontal gap between row items, x row height
    scheme: "green",
  };
  var DEFAULT_ARROW = "M32 0 H68 V88 H100 L50 150 L0 88 H32 Z";
  // Families that already have an @font-face rule on this page (rules are never rewritten: re-parsing a style
  // sheet makes Gameface fetch every font in it again, all at once).
  var loadedFamilies = {};

  function registerTheme(def, base) {
    if (!def || !def.id) return;
    var json = JSON.stringify(def);
    var known = THEMES[def.id];
    if (known && known.json === json && known.base === (base || "")) return;
    var fonts = {};
    (def.fonts || []).forEach(function (f) { fonts[f.family] = f; });
    THEMES[def.id] = { def: def, base: base || "", fonts: fonts, json: json, fontsLoaded: false };
  }

  // A theme's fonts are added to the page the first time one of its signs is drawn, one style element per theme.
  function ensureFonts(theme) {
    if (!theme || theme.fontsLoaded) return;
    theme.fontsLoaded = true;
    var css = "";
    (theme.def.fonts || []).forEach(function (f) {
      if (!f.file || loadedFamilies[f.family]) return;
      loadedFamilies[f.family] = true;
      var url = /^[a-z]+:\/\//.test(f.file) ? f.file : theme.base + f.file;
      css += '@font-face { font-family: "' + f.family + '"; src: url("' + url + '"); }\n';
    });
    if (!css) return;
    var style = document.createElement("style");
    style.textContent = css;
    document.head.appendChild(style);
  }

  function useTheme(doc) {
    if (doc && doc._theme) registerTheme(doc._theme, doc._themeBase);
    if (doc && doc._libraries) for (var id in doc._libraries) registerLibrary(doc._libraries[id]);
    T = THEMES[(doc && doc.theme) || "us"] || THEMES.us || THEMES[Object.keys(THEMES)[0]] || { def: {}, base: "", fonts: {}, fontsLoaded: true };
    ensureFonts(T);
    DEFAULTS = {};
    for (var k in BASE_DEFAULTS) DEFAULTS[k] = BASE_DEFAULTS[k];
    var d = T.def.defaults || {};
    for (var j in d) DEFAULTS[j] = d[j];
    // Designs are measured in the theme's units: inches, or millimeters for metric countries.
    ppu = ppi / (T.def.units === "mm" ? 25.4 : 1);
  }

  var ppu = 3;
  // Set while drawing a sign's glow (see hsRender).
  var glowOnly = false;
  var ppi = 3;
  // Assets resolve relative to this script so the renderer also works when loaded into the game's
  // main UI page (the editor preview), not only from renderer.html.
  var BASE = ((document.currentScript && document.currentScript.src) || "").replace(/[^\/]*$/, "");
  var annotate = false;

  // Tags an element with the design path of the item it renders, so the editor can map clicks back.
  function tag(e, path) {
    if (annotate && e && path != null) e.setAttribute("data-sb-path", path);
    return e;
  }

  // Theme units (inches or millimeters) to CSS pixels.
  function px(v) {
    return (Math.round(v * ppu * 100) / 100) + "px";
  }

  function el(tag, className, style) {
    var e = document.createElement(tag);
    if (className) e.className = className;
    if (style) for (var k in style) e.style[k] = style[k];
    return e;
  }

  function scheme(name) {
    var schemes = T.def.schemes || {};
    return schemes[name] || schemes[DEFAULTS.scheme] || schemes[Object.keys(schemes)[0]] || { bg: "#006b45", fg: "#ffffff" };
  }

  // ---------------------------------------------------------------- element heights

  // Nominal height (inches) of an element, used for spacing rules.
  function heightOf(item) {
    if (!item) return 0;
    switch (item.type) {
      case "text": return item.height || DEFAULTS.textHeight;
      case "shield": return item.height || DEFAULTS.shieldHeight;
      case "symbol": return item.height || DEFAULTS.shieldHeight;
      case "arrow": return item.height || DEFAULTS.arrowHeight;
      case "diagram": return item.height || DEFAULTS.arrowHeight * 2.2;
      case "led": return (item.height || DEFAULTS.textHeight * 0.8) * Math.max(1, (item.lines || []).length) * 1.5;
      case "spacer": return item.height || 0;
      case "row":
      case "column":
      case "panel":
      case "chip":
      case "tab":
        var h = 0;
        (item.items || []).forEach(function (c) { h = Math.max(h, heightOf(c)); });
        return h;
      default: return 0;
    }
  }

  // ---------------------------------------------------------------- elements

  // Font size and vertical offset per letter height: "scale" = em / cap height, "offset" puts the capitals'
  // top at the top of the box (from the font's metrics; Roadgeek 2014 is 1.75 and 0.125).
  // "weight" picks a face of a family the game itself provides (e.g. "Noto Sans JP" bold), which has no font file.
  var LED_COLOR = "#ffb000";

  // Family names are quoted: some are not valid bare CSS names (e.g. "Perfect DOS VGA 437").
  function quoted(family) {
    return family ? '"' + String(family).replace(/"/g, "") + '"' : family;
  }

  function metrics(family) {
    var f = T.fonts[family];
    return { scale: (f && f.scale) || 1.75, offset: f && f.offset != null ? f.offset : 0.125, weight: (f && f.weight) || "normal" };
  }

  // <tracking>: extra space between letters, in hundredths of the letter height (negative tightens).
  function textBox(text, h, family, color, tracking) {
    var m = metrics(family);
    var e = el("div", "sb-text", {
      fontFamily: quoted(family), fontWeight: m.weight, fontSize: px(h * m.scale), lineHeight: px(h), height: px(h), top: px(h * m.offset), color: color,
    });
    if (tracking) {
      // Letter spacing also follows the last letter: take it back so the text stays centered.
      e.style.letterSpacing = px(h * tracking / 100);
      e.sbMarginRight = -h * tracking / 100;
      e.style.marginRight = px(e.sbMarginRight);
    }
    e.textContent = text;
    return e;
  }

  function renderText(item, ctx) {
    var h = item.height || DEFAULTS.textHeight;
    // On a message board, legends are LED lettering (unless the part picks a font).
    if (ctx.led && !item.font) return ledText(item.text || "", h, item.color || ctx.fg, ctx.font);
    return textBox(item.text || "", h, item.font || ctx.font, item.color || ctx.fg, item.tracking);
  }

  // 5 x 7 dot-matrix letters, as on LED message boards: 7 rows of 5 bits each (top row first).
  var LED_GLYPHS = {
    "A": "0e11111f111111", "B": "1e11111e11111e", "C": "0e11101010110e", "D": "1c12111111121c", "E": "1f10101e10101f",
    "F": "1f10101e101010", "G": "0e11101711110f", "H": "1111111f111111", "I": "0e04040404040e", "J": "0702020202120c",
    "K": "11121418141211", "L": "1010101010101f", "M": "111b1515111111", "N": "11111915131111", "O": "0e11111111110e",
    "P": "1e11111e101010", "Q": "0e11111115120d", "R": "1e11111e141211", "S": "0f10100e01011e", "T": "1f040404040404",
    "U": "1111111111110e", "V": "11111111110a04", "W": "1111111515150a", "X": "11110a040a1111", "Y": "1111110a040404",
    "Z": "1f01020408101f", "0": "0e11131519110e", "1": "040c040404040e", "2": "0e11010204081f", "3": "1f02040201110e",
    "4": "02060a121f0202", "5": "1f101e0101110e", "6": "0608101e11110e", "7": "1f010204080808", "8": "0e11110e11110e",
    "9": "0e11110f01020c", " ": "00000000000000", ".": "00000000000c0c", ",": "000000000c0408", ":": "000c0c000c0c00",
    "-": "0000001f000000", "/": "00010204081000", "!": "04040404040004", "?": "0e110102040004", "$": "040f140e051e04",
    "&": "0c12140815120d", "'": "0c040800000000", "(": "02040808080402", ")": "08040202020408", "+": "0004041f040400",
    "%": "18190204081303", "#": "0a0a1f0a1f0a0a", "\"": "0a0a0a00000000", "@": "0e11010d15150e",
    "=": "00001f001f0000", "<": "02040810080402", ">": "08040201020408", "*": "0004150e150400",
    "Б": "1f10101e11111e", "Г": "1f101010101010", "Д": "060a0a0a0a1f11", "Ж": "15150e040e1515", "З": "1e01010e01011e",
    "И": "11111315191111", "Л": "07090909090911", "П": "1f111111111111", "Ф": "040e1515150e04", "Ц": "12121212121f01",
    "Ч": "1111110f010101", "Ш": "1515151515151f", "Щ": "15151515151f01", "Ъ": "1808080e09090e", "Ы": "11111119151519",
    "Ь": "1010101e11111e", "Э": "1e01010701011e", "Ю": "1215151d151512", "Я": "0f11110f050911", "Є": "0e11101c10110e",
    "Ґ": "011f1010101010", "Æ": "0f14141f141417", "Ø": "0e13151515190e", "Œ": "0f14141714140f", "Ł": "08080c0818080f",
    "Đ": "1c12111d11121c", "Þ": "101e11111e1010", "ẞ": "0e111116111116", "°": "0c12120c000000", "_": "0000000000001f",
    ";": "000c0c000c0408", "–": "0000001f000000", "·": "00000004000000", "•": "00000e0e0e0000", "…": "00000000000015",
    "€": "07081e081e0807", "£": "0609081c08081f", "¥": "110a1f041f0404", "[": "0e08080808080e", "]": "0e02020202020e",
    "\\": "00100804020100", "|": "04040404040404", "^": "040a1100000000", "~": "00000815020000", "←": "0004081f080400",
    "→": "0004021f020400", "↑": "040e1504040400", "↓": "00040404150e04", "¡": "04000404040404", "¿": "0400040810110e",
    "«": "00050a140a0500", "»": "00140a050a1400",
  };
  // Letters that look the same as another one.
  var LED_SAME = {
    "А": "A", "В": "B", "Е": "E", "К": "K", "М": "M", "Н": "H", "О": "O", "Р": "P", "С": "C", "Т": "T", "У": "Y", "Х": "X", "І": "I", "Ј": "J", "Ѕ": "S",
    "Ð": "Đ", "ß": "ẞ", "—": "–", "−": "–", "‑": "-", "’": "'", "‘": "'", "“": "\"", "”": "\"", "„": "\"", "º": "°", "\u00a0": " ",
  };
  // Accents, as rows of 5 bits: "up" ends one empty row above the letter ("ring" touches it), "down" hangs right below it.
  // <on>: accented letters and their bases, in pairs.
  var LED_ACCENTS = [
    { up: ["02", "04"], on: "ÁAÉEÍIÓOÚUÝYĆCĹLŃNŔRŚSŹZЃГЌК" },
    { up: ["08", "04"], on: "ÀAÈEÌIÒOÙUẀWỲY" },
    { up: ["04", "0a"], on: "ÂAÊEÎIÔOÛUĈCĜGĤHĴJŜSŴWŶY" },
    { up: ["0a"], on: "ÄAËEÏIÖOÜUŸYЁEЇI" },
    { up: ["0d", "16"], on: "ÃAÑNÕOĨIŨU" },
    { up: ["04", "0a", "04"], touch: true, on: "ÅAŮU" },
    { up: ["0a", "04"], on: "ČCĎDĚEŇNŘRŠSŤTŽZĽLǍAǏIǑOǓU" },
    { up: ["11", "0e"], on: "ĂAĔEĞGĬIŎOŬUЙИЎY" },
    { up: ["05", "0a"], on: "ŐOŰU" },
    { up: ["0e"], on: "ĀAĒEĪIŌOŪU" },
    { up: ["04"], on: "ĊCĖEĠGİIŻZ" },
    { down: ["04", "08"], on: "ÇCŞSŢTȘSȚTĢGĶKĻLŅNŖR" },
    { down: ["02", "03"], on: "ĄAĘEĮIŲU" },
  ];
  var ledAccents = null;

  // A character's dots: { bits: 7 rows of 5 bits, up, down, touch }; null for one there is no dot-matrix letter for.
  function ledGlyph(ch) {
    if (!ledAccents) {
      ledAccents = {};
      LED_ACCENTS.forEach(function (a) {
        for (var i = 0; i < a.on.length; i += 2) ledAccents[a.on.charAt(i)] = { base: a.on.charAt(i + 1), up: a.up || [], down: a.down || [], touch: a.touch };
      });
    }
    var accent = ledAccents[ch];
    var base = accent ? accent.base : ch;
    var bits = LED_GLYPHS[LED_SAME[base] || base];
    return bits ? { bits: bits, up: accent ? accent.up : [], down: accent ? accent.down : [], touch: accent && accent.touch } : null;
  }

  // Rows of dots <text>'s accents need above and below its letters.
  function ledOverhang(text) {
    var over = { up: 0, down: 0 };
    String(text).toUpperCase().split("").forEach(function (ch) {
      var g = ledGlyph(ch);
      if (!g) return;
      if (g.up.length) over.up = Math.max(over.up, g.up.length + (g.touch ? 0 : 1));
      over.down = Math.max(over.down, g.down.length);
    });
    return over;
  }

  // LED lettering: one dot per lit pixel of each letter, <h> tall (7 dots), in <color>. Accents reach above and below
  // <h>. Characters without a dot-matrix letter (Chinese, Japanese...) are drawn in <font>, lit in the same color.
  function ledText(text, h, color, font) {
    var runs = [];
    String(text).toUpperCase().split("").forEach(function (ch) {
      var dots = !!ledGlyph(ch), last = runs[runs.length - 1];
      if (last && last.dots === dots) last.text += ch;
      else runs.push({ dots: dots, text: ch });
    });
    if (runs.length < 2 && (!runs.length || runs[0].dots)) return ledRun(runs.length ? runs[0].text : "", h, color);
    var line = el("div", "sb-led-line", { display: "flex", flexDirection: "row", alignItems: "center", height: px(h) });
    runs.forEach(function (run, i) {
      var e = run.dots ? ledRun(run.text, h, color) : textBox(run.text, h, font, color);
      if (!run.dots) {
        e.style.fontFamily = quoted(font) + ', "Noto Sans JP", "Noto Sans SC", "Noto Sans KR", "Noto Sans"';
        // The sign font's size and shift are its own; these fill the line about as the dot-matrix letters do.
        e.style.fontSize = px(h * 1.1);
        e.style.top = "0px";
        if (glowOnly) e.style.visibility = "visible";
      }
      if (i > 0) e.style.marginLeft = px(h / 7);
      line.appendChild(e);
    });
    return line;
  }

  // One stretch of dot-matrix letters.
  function ledRun(text, h, color) {
    var chars = text.split("");
    var pitch = h / 7, dot = pitch * 0.8;
    var over = ledOverhang(text);
    var d = [];
    var row = function (bits, i, y) {
      for (var col = 0; col < 5; col++) {
        if (!(bits & (16 >> col))) continue;
        var x = (i * 6 + col) * pitch;
        d.push("M" + x.toFixed(2) + " " + ((y + over.up) * pitch).toFixed(2) + "h" + dot.toFixed(2) + "v" + dot.toFixed(2) + "h-" + dot.toFixed(2) + "Z");
      }
    };
    chars.forEach(function (ch, i) {
      var g = ledGlyph(ch);
      for (var r = 0; r < 7; r++) row(parseInt(g.bits.substr(r * 2, 2), 16), i, r);
      g.up.forEach(function (bits, k) { row(parseInt(bits, 16), i, k - g.up.length - (g.touch ? 0 : 1)); });
      g.down.forEach(function (bits, k) { row(parseInt(bits, 16), i, 7 + k); });
    });
    var w = Math.max(1, chars.length * 6 - 1) * pitch;
    var full = h + (over.up + over.down) * pitch;
    var ns = "http://www.w3.org/2000/svg";
    var svg = document.createElementNS(ns, "svg");
    svg.setAttribute("class", "sb-led");
    svg.setAttribute("viewBox", "0 0 " + w.toFixed(2) + " " + full.toFixed(2));
    svg.setAttribute("width", String(w * ppu));
    svg.setAttribute("height", String(full * ppu));
    if (d.length) {
      var path = document.createElementNS(ns, "path");
      path.setAttribute("d", d.join(""));
      path.setAttribute("fill", color);
      svg.appendChild(path);
    }
    // The glow pass (the lit parts of the sign at night) shows only LED lettering.
    if (glowOnly) svg.style.visibility = "visible";
    if (!over.up && !over.down) return svg;
    // Accents hang out of a box the letters' size, so the text lines up as it does without them.
    var box = el("div", null, { position: "relative", width: px(w), height: px(h), flexShrink: "0" });
    svg.style.position = "absolute";
    svg.style.left = "0px";
    svg.style.top = px(-over.up * pitch);
    box.appendChild(svg);
    return box;
  }

  // Whether a background color is light (white, yellow...), so white artwork needs an outline to show on it.
  function isLight(color) {
    var m = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(color || "");
    if (!m) return false;
    var hex = m[1].length === 3 ? m[1].replace(/./g, "$&$&") : m[1];
    var c = [0, 2, 4].map(function (i) { return parseInt(hex.substr(i, 2), 16) / 255; });
    return 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2] > 0.5;
  }

  // Route plates come from the theme: "img" (artwork, number on top), "ellipse", "rect" (colored plate with an
  // optional border) or "plain" (just colored text, e.g. UK primary route numbers). "onLight" replaces any of these
  // settings on light backgrounds (e.g. outlined artwork for a white shield), "onWide" for three-character numbers
  // (e.g. a larger number on a wide shield), "onSingle" for one-character numbers (e.g. a wider font).
  // On a route marker sign ("board": "markers") a plate stands alone: "backing" (the part's, else the theme plate's) is
  // the color of the square panel it is mounted on, "none" for a cut-out plate. The part's height includes it.
  function renderShield(item, ctx) {
    var shields = T.def.shields || {};
    var def = shields[item.network] || shields[Object.keys(shields)[0]] || {};
    var backing = item.backing != null ? item.backing : ctx.bare ? def.backing : null;
    if (backing === "none") backing = null;
    if (!backing && !ctx.bare) return renderPlate(item, ctx);
    var on = { font: ctx.font, fg: ctx.fg, bg: backing || "#000000", led: ctx.led };
    if (!backing) return renderPlate(item, on);
    var h = item.height || DEFAULTS.shieldHeight;
    var part = {};
    for (var k in item) part[k] = item[k];
    part.height = h * 0.9;
    var box = el("div", "sb-backing", {
      display: "flex", flexDirection: "row", justifyContent: "center", backgroundColor: backing, padding: px(h * 0.05), borderRadius: px(h * 0.06),
    });
    box.appendChild(renderPlate(part, on));
    return box;
  }

  function renderPlate(item, ctx) {
    var shields = T.def.shields || {};
    var def = shields[item.network] || shields[Object.keys(shields)[0]] || { shape: "rect", bg: "#ffffff", fg: "#000000" };
    var over = function (settings) {
      var merged = {};
      for (var k in def) merged[k] = def[k];
      for (k in settings) merged[k] = settings[k];
      def = merged;
    };
    if (def.onLight && isLight(ctx.bg)) over(def.onLight);
    var h = item.height || DEFAULTS.shieldHeight;
    var number = (def.prefix || "") + String(item.number != null ? item.number : "");
    // Three-character numbers take "onWide" (which can set their "font"); on plates with "wide", also the wider
    // artwork and "wideFont" (1.0's rule, kept so themes made for 1.0 draw as they did).
    var long = String(item.number || "").length >= 3;
    var wide = (long && def.wide) || 1;
    if (long && def.onWide) over(def.onWide);
    if (String(item.number != null ? item.number : "").length === 1 && def.onSingle) over(def.onSingle);
    var font = (wide > 1 && def.wideFont) || def.font || ctx.font;
    var shape = def.shape || (def.img ? "img" : "rect");
    // Three-character numbers are drawn smaller on artwork that has no wide version (it is stretched, not widened).
    var nh = h * (def.num || 0.6) * (wide > 1 && def.img && !def.wideImg ? 0.9 : 1);
    if (shape === "rect" || shape === "plain") {
      // Plates size to their text: padding either side, like European route number plates.
      var padX = h * (def.padX != null ? def.padX : 0.25);
      var label = textBox(number, nh, font, def.fg || ctx.fg);
      var plate = el("div", "sb-plate", {
        display: "flex", flexDirection: "row", alignItems: "center", justifyContent: "center",
        height: px(h), padding: "0px " + px(padX), minWidth: px(h * (def.minAspect || 0)),
        backgroundColor: shape === "plain" ? "transparent" : (def.bg || "#ffffff"),
        borderRadius: px(h * (def.radius != null ? def.radius : 0.12)),
      });
      if (def.border && shape !== "plain") {
        plate.style.border = px(h * (def.borderWidth || 0.06)) + " solid " + def.border;
      }
      label.style.top = "0px";
      label.style.marginTop = px(nh * metrics(font).offset);
      plate.appendChild(label);
      return plate;
    }
    var w = h * (def.aspect || 1) * wide;
    var box = el("div", "sb-shield", { width: px(w), height: px(h) });
    if (shape === "ellipse") {
      box.appendChild(el("div", null, {
        position: "absolute", left: "0px", top: "0px", width: px(w), height: px(h),
        borderRadius: px(h / 2), backgroundColor: def.bg || "#ffffff",
      }));
      if (def.border) {
        box.appendChild(el("div", null, {
          // Inset evenly on every side (the border is inside the box).
          position: "absolute", left: px(h * 0.06), top: px(h * 0.06), width: px(w - h * 0.12), height: px(h * 0.88),
          boxSizing: "border-box", borderRadius: px(h / 2), border: px(h * 0.02) + " solid " + def.border,
        }));
      }
    } else {
      var img = el("img", null, { width: px(w), height: px(h) });
      // "wideImg" is the artwork for three-character numbers (a wider shield), when the theme has one.
      img.src = T.base + ((wide > 1 && def.wideImg) || def.img);
      box.appendChild(img);
    }
    var m = metrics(font);
    var num = el("div", "sb-num", {
      // "dx": the number's center moved right by this fraction of the plate's width (artwork whose number box is off center).
      width: px(w), left: px(w * (def.dx || 0)), top: px(h * (def.top != null ? def.top : 0.3) + nh * m.offset),
      fontFamily: quoted(font), fontWeight: m.weight, fontSize: px(nh * m.scale), lineHeight: px(nh), height: px(nh), color: def.fg || def.color || "#000000",
    });
    num.textContent = number;
    box.appendChild(num);
    return box;
  }

  // 1.0's arrow directions: the theme's single "arrow" (drawn pointing down) turned this far.
  var ARROWS = {
    down: 0, up: 180, left: 90, right: -90, "down-left": 45, "down-right": -45, "up-left": 135, "up-right": -135,
  };
  // Lane arrows saved before arrows had styles have none: these directions are lane arrows, everything else straight.
  var LANE_DIRECTION = /^((turn|split|slight|corner|add)-(left|right)|fork)$/;
  var VECTORS = {
    up: [0, -1], down: [0, 1], left: [-1, 0], right: [1, 0], "up-left": [-1, -1], "up-right": [1, -1], "down-left": [-1, 1], "down-right": [1, 1],
  };

  // ---------------------------------------------------------------- symbol libraries
  //
  // Arrows, the road diagram arrowhead and symbols come from symbol libraries (Symbols/<id>/library.json), which
  // themes list ("libraries": ["mutcd"], or "mutcd/overhead" for one arrow category); "basic" (1.0's arrows) comes
  // last for every theme. An arrow can also borrow another library's ("library": "uk"). A library's arrows are grouped
  // in categories (an arrow's "style": "" is "standard"); each shape says how it is drawn ("frame") and which other
  // directions it gives:
  //  - "straight": 150 units long in the direction it "points", centered on (50, 75); "rotate" lists the turns
  //    (degrees clockwise) that give more directions, "mirror" ("x", "y" or "both") the mirror images (a diagonal that
  //    is not at 45 degrees leans the same way in every corner);
  //  - "standing": pointing up, standing on the bottom of a box 150 tall; with a "side" ("left" or "right") its
  //    direction is "<name>-<side>" and "mirror": true gives the other side, without one it is the name alone.
  var LIBS = {};
  var libsVersion = 0;

  function registerLibrary(lib) {
    if (!lib || !lib.id) return;
    var json = JSON.stringify(lib);
    if (LIBS[lib.id] && LIBS[lib.id].json === json) return;
    LIBS[lib.id] = { def: lib, json: json };
    libsVersion++;
  }

  // The theme's libraries, most important first: [{ lib, only (one arrow category, or null) }]; an arrow borrowing a
  // library ("library") has that one. Every design draws with them, made with 1.0 or since (1.0's arrows and road
  // diagram arrowheads are the same size as the theme's, so its signs keep their layout).
  function themeLibs(borrowed) {
    var list = [];
    (borrowed ? [borrowed] : T.def.libraries || []).forEach(function (entry) {
      var parts = String(entry).split("/");
      if (LIBS[parts[0]]) list.push({ lib: LIBS[parts[0]].def, only: parts[1] || null });
    });
    // A borrowed library's arrows are its own (missing directions fall back to 1.0's arrow).
    if (!borrowed && LIBS.basic && !list.some(function (l) { return l.lib.id === "basic"; })) list.push({ lib: LIBS.basic.def, only: null });
    return list;
  }

  function nameOf(v) {
    var x = Math.round(v[0]), y = Math.round(v[1]);
    for (var k in VECTORS) if (VECTORS[k][0] === x && VECTORS[k][1] === y) return k;
    return null;
  }

  // The directions a shape gives: [{ dir, rot, sx, sy, mirror (standing arrows) }], the way it is drawn first.
  function shapeDirections(key, shape) {
    var out = [];
    if (shape.frame === "straight") {
      var v = VECTORS[shape.points];
      if (!v) return out;
      out.push({ dir: shape.points, rot: 0, sx: 1, sy: 1 });
      (shape.rotate || []).forEach(function (deg) {
        var r = deg * Math.PI / 180, cos = Math.cos(r), sin = Math.sin(r);
        var dir = nameOf([v[0] * cos - v[1] * sin, v[0] * sin + v[1] * cos]);
        if (dir) out.push({ dir: dir, rot: deg, sx: 1, sy: 1 });
      });
      var m = shape.mirror;
      var flips = m === "both" ? [[-1, 1], [1, -1], [-1, -1]] : m === "x" ? [[-1, 1]] : m === "y" ? [[1, -1]] : [];
      flips.forEach(function (f) {
        var dir = nameOf([v[0] * f[0], v[1] * f[1]]);
        if (dir) out.push({ dir: dir, rot: 0, sx: f[0], sy: f[1] });
      });
    } else if (shape.frame === "standing" && shape.side) {
      out.push({ dir: key + "-" + shape.side, mirror: false });
      if (shape.mirror) out.push({ dir: key + "-" + (shape.side === "left" ? "right" : "left"), mirror: true });
    } else if (shape.frame === "standing") {
      out.push({ dir: key, mirror: false });
    }
    return out;
  }

  // The theme's arrow categories: [{ id, label, title, perRow, order, ways: { direction: { shape, ... } } }], in
  // the order its libraries list them. Each direction comes from the most important library that has it: drawn that
  // way if it can, else turned or mirrored. The theme's own "arrow" (1.0's single straight arrow) comes after its
  // libraries, before the basic one.
  function arrowCategories(borrowed) {
    var cacheKey = borrowed ? "categoriesFrom:" + borrowed : "categories";
    if (T[cacheKey] && T[cacheKey + "Version"] === libsVersion) return T[cacheKey];
    var cats = [], byId = {};
    var add = function (id, info, shapes) {
      var c = byId[id];
      if (!c) {
        c = byId[id] = { id: id, label: info.label || id, title: info.title || "", perRow: info.perRow || 4, order: (info.order || []).slice(), ways: {} };
        cats.push(c);
      }
      var keys = Object.keys(shapes || {});
      var found = keys.map(function (k) { return shapeDirections(k, shapes[k]).map(function (w) { w.shape = shapes[k]; return w; }); });
      // Shapes drawn pointing a way win over turned or mirrored ones (within one library).
      [0, 1].forEach(function (pass) {
        found.forEach(function (ws) {
          ws.forEach(function (w, i) {
            if ((i === 0) !== (pass === 0) || c.ways[w.dir]) return;
            c.ways[w.dir] = w;
            if (c.order.indexOf(w.dir) < 0) c.order.push(w.dir);
          });
        });
      });
    };
    var own = function () {
      if (T.def.arrow && !borrowed) add("standard", {}, { down: { frame: "straight", d: T.def.arrow, points: "down", rotate: [180, 90, -90, 45, -45, 135, -135] } });
      own = function () {};
    };
    themeLibs(borrowed).forEach(function (l) {
      if (l.lib.id === "basic") own();
      var arrows = l.lib.arrows || {};
      Object.keys(arrows).forEach(function (id) {
        if (!l.only || l.only === id) add(id, arrows[id], arrows[id].shapes);
      });
    });
    own();
    T[cacheKey] = cats;
    T[cacheKey + "Version"] = libsVersion;
    return cats;
  }

  function category(id, borrowed) {
    var cats = arrowCategories(borrowed);
    for (var i = 0; i < cats.length; i++) if (cats[i].id === id) return cats[i];
    return null;
  }

  // Where an arrow's shape comes from: its style's category (in the library it borrows from, if any), else the
  // straight or lane arrows, else 1.0's arrow.
  function arrowWay(style, dir, borrowed) {
    var id = style || (LANE_DIRECTION.test(dir) ? "lane" : "standard");
    var c = category(id, borrowed), s = category("standard", borrowed), l = category("lane", borrowed);
    return (c && c.ways[dir]) || (s && s.ways[dir]) || (l && l.ways[dir]) ||
      { shape: { frame: "straight", d: T.def.arrow || DEFAULT_ARROW, points: "down" }, rot: ARROWS[dir] || 0, sx: 1, sy: 1 };
  }

  // Corner and control points of a path made of absolute M/L/H/V/C commands (enough to find a rotated arrow's
  // bounds; control points can only make them a little loose).
  function pathPoints(d) {
    var pts = [], x = 0, y = 0, re = /([MLHVCZ])([^MLHVCZ]*)/gi, m;
    while ((m = re.exec(d))) {
      var n = (m[2].match(/-?[\d.]+/g) || []).map(Number);
      var c = m[1].toUpperCase();
      if (c === "M" || c === "L" || c === "C") { for (var i = 0; i + 1 < n.length; i += 2) { x = n[i]; y = n[i + 1]; pts.push([x, y]); } }
      else if (c === "H") { n.forEach(function (v) { x = v; pts.push([x, y]); }); }
      else if (c === "V") { n.forEach(function (v) { y = v; pts.push([x, y]); }); }
    }
    return pts.length ? pts : [[0, 0], [100, 150]];
  }

  // An arrow's outline, its transform and the box that fits it (in the shape's 150-unit space).
  function arrowGeometry(style, dir, borrowed) {
    var w = arrowWay(style, dir || "down", borrowed && LIBS[borrowed] ? borrowed : null);
    var d = w.shape.d, transform = null, vb;
    if (w.shape.frame === "standing") {
      if (w.mirror) transform = "translate(100 0) scale(-1 1)";
      if (/a/i.test(d)) {
        vb = [0, 0, 100, 150]; // arcs: the shape fills the box
      } else {
        // As wide as the shape, as tall as the box, so standing arrows of one size stand level in a row.
        var lx0 = 1e9, lx1 = -1e9;
        pathPoints(d).forEach(function (p) { lx0 = Math.min(lx0, p[0]); lx1 = Math.max(lx1, p[0]); });
        vb = w.mirror ? [100 - lx1, 0, lx1 - lx0, 150] : [lx0, 0, lx1 - lx0, 150];
      }
    } else {
      var rot = w.rot, sx = w.sx, sy = w.sy;
      if (rot) transform = "rotate(" + rot + " 50 75)";
      else if (sx < 0 || sy < 0) transform = "translate(50 75) scale(" + sx + " " + sy + ") translate(-50 -75)";
      var r = rot * Math.PI / 180, cos = Math.cos(r), sin = Math.sin(r);
      var x0 = 1e9, y0 = 1e9, x1 = -1e9, y1 = -1e9;
      pathPoints(d).forEach(function (p) {
        var dx = (p[0] - 50) * sx, dy = (p[1] - 75) * sy;
        var X = 50 + dx * cos - dy * sin, Y = 75 + dx * sin + dy * cos;
        x0 = Math.min(x0, X); y0 = Math.min(y0, Y); x1 = Math.max(x1, X); y1 = Math.max(y1, Y);
      });
      vb = [x0, y0, x1 - x0, y1 - y0];
    }
    return { d: d, transform: transform, viewBox: vb };
  }

  // Arrows are as long as their height in the direction they point, with a box that fits them (so diagonal and sideways arrows are never clipped).
  function renderArrow(item, ctx) {
    var h = item.height || DEFAULTS.arrowHeight;
    var ns = "http://www.w3.org/2000/svg";
    var svg = document.createElementNS(ns, "svg");
    var path = document.createElementNS(ns, "path");
    var g = arrowGeometry(item.style, item.direction || "down", item.library);
    var vb = g.viewBox;
    path.setAttribute("d", g.d);
    if (g.transform) path.setAttribute("transform", g.transform);
    var unit = h / 150;
    svg.setAttribute("viewBox", vb.join(" "));
    svg.setAttribute("width", String(vb[2] * unit * ppu));
    svg.setAttribute("height", String(vb[3] * unit * ppu));
    path.setAttribute("fill", item.color || ctx.fg);
    svg.appendChild(path);
    return svg;
  }

  // ---------------------------------------------------------------- symbols

  // A library symbol ("symbol": "<library>/<id>"): its view box and filled parts ("currentColor" is the legend color).
  function symbolOf(ref) {
    var parts = String(ref || "").split("/");
    var lib = LIBS[parts[0]];
    return (lib && lib.def.symbols && lib.def.symbols[parts.slice(1).join("/")]) || null;
  }

  // Box proportions, from the MUTCD's boxed symbols: border width, outer corner radius, and the square the symbol
  // fits in, per unit of the box's size.
  var SYMBOL_BOX = { border: 0.0209, radius: 0.0626, inner: 0.7084 };

  function roundRect(x, y, w, h, r) {
    return "M" + (x + r) + " " + y + "H" + (x + w - r) + "A" + r + " " + r + " 0 0 1 " + (x + w) + " " + (y + r) +
      "V" + (y + h - r) + "A" + r + " " + r + " 0 0 1 " + (x + w - r) + " " + (y + h) +
      "H" + (x + r) + "A" + r + " " + r + " 0 0 1 " + x + " " + (y + h - r) +
      "V" + (y + r) + "A" + r + " " + r + " 0 0 1 " + (x + r) + " " + y + "Z";
  }

  // A symbol as tall as the part, or ("box": { ... }) centered in a square box that tall, with an optional
  // "background" (none by default) and border ("border": false hides it; "borderColor", the legend color by default).
  // A symbol whose library is missing leaves its space empty.
  function renderSymbol(item, ctx) {
    var h = item.height || DEFAULTS.shieldHeight;
    var ns = "http://www.w3.org/2000/svg";
    var svg = document.createElementNS(ns, "svg");
    var sym = symbolOf(item.symbol);
    var color = item.color || ctx.fg;
    var vb = sym && sym.viewBox && sym.viewBox.length === 4 ? sym.viewBox : [0, 0, 100, 100];
    var drawParts = function (parent) {
      ((sym && sym.parts) || []).forEach(function (p) {
        var path = document.createElementNS(ns, "path");
        path.setAttribute("d", p.d);
        path.setAttribute("fill", p.fill === "currentColor" ? color : p.fill);
        if (p.transform) path.setAttribute("transform", p.transform);
        if (p.rule) path.setAttribute("fill-rule", p.rule);
        parent.appendChild(path);
      });
    };
    if (!item.box) {
      var w = sym ? h * vb[2] / vb[3] : h;
      svg.setAttribute("viewBox", vb.join(" "));
      svg.setAttribute("width", String(w * ppu));
      svg.setAttribute("height", String(h * ppu));
      drawParts(svg);
      return svg;
    }
    svg.setAttribute("viewBox", "0 0 " + h + " " + h);
    svg.setAttribute("width", String(h * ppu));
    svg.setAttribute("height", String(h * ppu));
    var r = h * SYMBOL_BOX.radius, b = h * SYMBOL_BOX.border;
    var shape = function (d, fill, rule) {
      var e = document.createElementNS(ns, "path");
      e.setAttribute("d", d);
      e.setAttribute("fill", fill);
      if (rule) e.setAttribute("fill-rule", rule);
      svg.appendChild(e);
    };
    var box = item.box;
    if (box.background) shape(roundRect(0, 0, h, h, r), box.background);
    if (box.border !== false) shape(roundRect(0, 0, h, h, r) + roundRect(b, b, h - b * 2, h - b * 2, r - b), box.borderColor || color, "evenodd");
    var k = h * SYMBOL_BOX.inner / Math.max(vb[2], vb[3]);
    var g = document.createElementNS(ns, "g");
    g.setAttribute("transform", "translate(" + (h / 2 - (vb[0] + vb[2] / 2) * k) + " " + (h / 2 - (vb[1] + vb[3] / 2) * k) + ") scale(" + k + ")");
    drawParts(g);
    svg.appendChild(g);
    return svg;
  }

  // ---------------------------------------------------------------- diagrams and message boards

  // A road diagram (the arrow of a diagrammatic sign): a wide through arrow with dashed lane lines and a branch
  // curving off (exit left / right), a fork, or a roundabout with its exits. Drawn as filled shapes (lane lines are
  // separate dashes in the background color), sized by its height. An exit's "sharedLanes" (0 or 1) is how many of
  // its lanes are also through lanes (an option lane); the others are exit-only lanes beside the through lanes that
  // end at the exit. Without it every exit lane is drawn from the through lanes, as diagrams were first drawn.
  function renderDiagram(item, ctx) {
    var L = 14, headLen = 25, headOver = 11;
    var fg = item.color || ctx.fg, gapColor = ctx.bg;
    var shapes = [], dashes = [];
    var shape = item.shape || "exit-left";
    var rect = function (x, y, w, h) { return [[x, y], [x + w, y], [x + w, y + h], [x, y + h]]; };
    // An arrowhead at <e> pointing along <d>. Its base reaches a little back into the shaft, so no seam of
    // background shows between them (anti-aliased edges that only touch leave a faint line).
    var head = function (e, d, half) {
      var n = [-d[1], d[0]], back = 0.8, len = lengthFor(half);
      var b = [e[0] - d[0] * back, e[1] - d[1] * back];
      return [[b[0] + n[0] * half, b[1] + n[1] * half], [e[0] + d[0] * len, e[1] + d[1] * len], [b[0] - n[0] * half, b[1] - n[1] * half]];
    };
    // Arrowheads for three lanes or more grow with them, wider and longer (a fixed size looked squeezed on a wide
    // branch, its lane lines running into it). One and two lanes keep theirs.
    var halfFor = function (lanes) { return lanes * L / 2 + headOver + Math.max(0, lanes - 2) * L * 0.3; };
    var lengthFor = function (half) { return headLen * (1 + Math.max(0, half / halfFor(2) - 1) * 0.5); };
    // A library's arrowhead (the first of the theme's libraries that has one; the MUTCD's: a rounded tip, rounded
    // corners and a back edge swept slightly back from the shaft), else a plain triangle. Its outline as (back from
    // the tip, across) per unit of half-width, ending where the back edge leaves the side; the back edge then runs at
    // "backSlope" and meets a shaft <shaftHalf> wide at headBack().
    var libHead = null;
    themeLibs().forEach(function (l) { if (!libHead && !l.only && l.lib.diagramHead) libHead = l.lib.diagramHead; });
    var mutcd = !!libHead;
    var HEAD = mutcd ? libHead.outline : [];
    var BACK = HEAD[HEAD.length - 1] || [0, 0], SLOPE = mutcd ? libHead.backSlope || 0 : 0;
    var headBack = function (half, shaftHalf) { return (BACK[0] - (BACK[1] - shaftHalf / half) * SLOPE) * half; };
    // A MUTCD arrowhead pointing along <d> from a shaft that ends at <e>, its tip where the plain arrowhead's is (so
    // diagrams keep their size). A head longer than that reaches back over the shaft's end; a shorter one brings a
    // piece of shaft to meet it. Either way it ends one unit into the shaft, so no seam shows.
    var mutcdHead = function (e, d, half, shaftHalf) {
      var n = [-d[1], d[0]], hb = headBack(half, shaftHalf), len = lengthFor(half);
      var tip = [e[0] + d[0] * len, e[1] + d[1] * len];
      var pt = function (back, across) { return [tip[0] - d[0] * back + n[0] * across, tip[1] - d[1] * back + n[1] * across]; };
      var side = HEAD.map(function (p) { return [p[0] * half, p[1] * half]; }).concat([[hb, shaftHalf], [Math.max(hb, len) + 1, shaftHalf]]);
      return side.map(function (p) { return pt(p[0], p[1]); }).concat(side.slice(1).reverse().map(function (p) { return pt(p[0], -p[1]); }));
    };
    var dash = function (cx, cy, dx, dy) {
      // A dash 8 long and 2 wide centered on (cx, cy) along (dx, dy).
      var nx = -dy, ny = dx;
      dashes.push([[cx - dx * 4 + nx, cy - dy * 4 + ny], [cx + dx * 4 + nx, cy + dy * 4 + ny], [cx + dx * 4 - nx, cy + dy * 4 - ny], [cx - dx * 4 - nx, cy - dy * 4 - ny]]);
    };
    if (shape === "roundabout") {
      // Ring around (0, 0), entry from below, an arm with an arrowhead per exit.
      var R = 32, band = 11;
      for (var k = 0; k < 40; k++) {
        var a0 = k / 40 * Math.PI * 2, a1 = (k + 1.15) / 40 * Math.PI * 2;
        shapes.push([[Math.cos(a0) * (R - band / 2), Math.sin(a0) * (R - band / 2)], [Math.cos(a0) * (R + band / 2), Math.sin(a0) * (R + band / 2)],
          [Math.cos(a1) * (R + band / 2), Math.sin(a1) * (R + band / 2)], [Math.cos(a1) * (R - band / 2), Math.sin(a1) * (R - band / 2)]]);
      }
      shapes.push(rect(-band / 2, R, band, 50));
      var angles = { left: Math.PI, up: -Math.PI / 2, right: 0, "up-left": -Math.PI * 3 / 4, "up-right": -Math.PI / 4 };
      (item.exits || ["left", "up", "right"]).forEach(function (exit) {
        var a = angles[exit];
        if (a == null) return;
        var d = [Math.cos(a), Math.sin(a)], n = [-d[1], d[0]];
        var s0 = R, s1 = R + band / 2 + 20;
        shapes.push([[d[0] * s0 + n[0] * band / 2, d[1] * s0 + n[1] * band / 2], [d[0] * s1 + n[0] * band / 2, d[1] * s1 + n[1] * band / 2],
          [d[0] * s1 - n[0] * band / 2, d[1] * s1 - n[1] * band / 2], [d[0] * s0 - n[0] * band / 2, d[1] * s0 - n[1] * band / 2]]);
        shapes.push(mutcd ? mutcdHead([d[0] * s1, d[1] * s1], d, band / 2 + headOver - 2, band / 2)
          : head([d[0] * s1, d[1] * s1], d, band / 2 + headOver - 2));
      });
    } else {
      var fork = shape === "fork";
      var exitLanes = Math.max(1, Math.round(item.exitLanes || 1));
      // A fork's branches: "lanesLeft" and "lanesRight", sharing one lane (an option lane) when "sharedLanes" is 1, so
      // the lanes before it are their sum less the shared one. Forks made before these settings have "exitLanes" on
      // each side, from the edges of their "lanes".
      var split = fork && item.lanesLeft != null;
      var forkLeft = split ? Math.max(1, Math.round(item.lanesLeft)) : exitLanes;
      var forkRight = split ? Math.max(1, Math.round(item.lanesRight != null ? item.lanesRight : item.lanesLeft)) : exitLanes;
      var lanes = split ? forkLeft + forkRight - Math.min(1, Math.max(0, Math.round(item.sharedLanes || 0)))
        : Math.max(1, Math.round(item.lanes || 2));
      var sw = lanes * L, sx = -sw / 2, bottom = 150, top = 0;
      // The through arrow's tip is at the top; with a MUTCD head the shaft starts where the head's back edge meets it.
      var throughHalf = halfFor(lanes), throughLen = lengthFor(throughHalf);
      var throughBack = mutcd ? Math.max(throughLen, headBack(throughHalf, sw / 2)) : throughLen;
      var shaftTop = fork ? 75 : top + throughBack;
      // Exit-only lanes (exits only): beside the through lanes, from the bottom up to where the exit leaves.
      var exitOnly = fork || item.sharedLanes == null ? 0 : Math.max(0, exitLanes - Math.min(1, Math.max(0, Math.round(item.sharedLanes))));
      shapes.push(rect(sx, shaftTop, sw, bottom - shaftTop));
      if (!fork) shapes.push(mutcd ? mutcdHead([0, top + throughLen], [0, -1], throughHalf, sw / 2) : head([0, shaftTop], [0, -1], throughHalf));
      for (var lane = 1; lane < lanes; lane++) {
        for (var y = bottom - 7; y > shaftTop + 6; y -= 15) dash(sx + lane * L, y, 0, -1);
      }
      var sides = shape === "exit-right" ? [1] : shape === "exit-left" ? [-1] : [-1, 1];
      sides.forEach(function (side) {
        var branchLanes = fork ? (side < 0 ? forkLeft : forkRight) : exitLanes;
        // A fork's branches bend on one radius (the wider one's), so their arrowheads end level.
        var bw = branchLanes * L, Rc = 46 + (fork ? Math.max(forkLeft, forkRight) * L : bw), sweep = 1.15;
        var cy = fork ? shaftTop + 4 : 122;
        if (exitOnly > 0) {
          var ow = exitOnly * L, ox = side < 0 ? sx - ow : sx + sw;
          // One unit into the through lanes and the branch, so no seam shows where they meet.
          shapes.push(rect(side < 0 ? ox : ox - 1, cy - 1, ow + 1, bottom - cy + 1));
          // Lane lines between the exit-only lanes and along the through lanes' edge: dashed, except a solid line
          // between exit-only and through lanes when no exit lane is shared.
          for (var ol = 0; ol < exitOnly; ol++) {
            var lx = side < 0 ? sx - ol * L : sx + sw + ol * L;
            if (ol === 0 && exitOnly === exitLanes) dashes.push(rect(lx - 1, cy - 1, 2, bottom - cy + 1));
            else for (var oy = bottom - 7; oy > cy; oy -= 15) dash(lx, oy, 0, -1);
          }
        }
        // The branch leaves the edge of the lanes below it going up, then bends off to its side.
        var startX = side < 0 ? sx - exitOnly * L + bw / 2 : sx + sw + exitOnly * L - bw / 2;
        var cx = startX + side * Rc;
        var at = function (phi, r) { return [cx - side * r * Math.cos(phi), cy + r * Math.sin(phi)]; };
        var outer = [], inner = [];
        for (var k2 = 0; k2 <= 14; k2++) {
          var phi = -sweep * k2 / 14;
          outer.push(at(phi, Rc + bw / 2));
          inner.push(at(phi, Rc - bw / 2));
        }
        shapes.push(outer.concat(inner.reverse()));
        var end = at(-sweep, Rc);
        var d = [side * Math.sin(sweep), -Math.cos(sweep)];
        var branchHalf = halfFor(branchLanes);
        shapes.push(mutcd ? mutcdHead(end, d, branchHalf, bw / 2) : head(end, d, branchHalf));
        // How far the head reaches back over the curve: lane lines stop short of it.
        var headOverCurve = mutcd ? Math.max(0, headBack(branchHalf, bw / 2) - lengthFor(branchHalf)) : 0;
        for (var bl = 1; bl < branchLanes; bl++) {
          var r = Rc - bw / 2 + bl * L;
          // Along the curve: five even steps, or, below exit-only lanes, on from their dashes every 15 units.
          var steps = [];
          if (exitOnly > 0) { for (var sd = 9; sd < r * sweep * 0.82; sd += 15) steps.push(-sd / r); }
          else { for (var k3 = 1; k3 < 5; k3++) steps.push(-sweep * (k3 / 5)); }
          steps.forEach(function (ph) {
            // Not under the arrowhead (a dash is 8 long: half of it either side).
            if (r * (sweep + ph) < headOverCurve + 4) return;
            var p0 = at(ph, r), p1 = at(ph - 0.01, r);
            var len = Math.hypot(p1[0] - p0[0], p1[1] - p0[1]) || 1;
            dash(p0[0], p0[1], (p1[0] - p0[0]) / len, (p1[1] - p0[1]) / len);
          });
        }
      });
    }
    var x0 = 1e9, y0 = 1e9, x1 = -1e9, y1 = -1e9;
    shapes.forEach(function (poly) { poly.forEach(function (pt) { x0 = Math.min(x0, pt[0]); y0 = Math.min(y0, pt[1]); x1 = Math.max(x1, pt[0]); y1 = Math.max(y1, pt[1]); }); });
    var h = item.height || DEFAULTS.arrowHeight * 2.2;
    var unit = h / (y1 - y0);
    var ns = "http://www.w3.org/2000/svg";
    var svg = document.createElementNS(ns, "svg");
    svg.setAttribute("viewBox", [x0, y0, x1 - x0, y1 - y0].join(" "));
    svg.setAttribute("width", String((x1 - x0) * unit * ppu));
    svg.setAttribute("height", String(h * ppu));
    var draw = function (poly, color) {
      var path = document.createElementNS(ns, "path");
      path.setAttribute("d", "M" + poly.map(function (pt) { return pt[0].toFixed(2) + " " + pt[1].toFixed(2); }).join(" L") + " Z");
      path.setAttribute("fill", color);
      svg.appendChild(path);
    };
    shapes.forEach(function (poly) { draw(poly, fg); });
    dashes.forEach(function (poly) { draw(poly, gapColor); });
    return svg;
  }

  // An LED display: lines of pixel lettering on a black panel (a variable message sign, or a price display inside a
  // sign).
  function renderMessage(item, ctx) {
    var h = item.height || DEFAULTS.textHeight * 0.8;
    var color = item.color || LED_COLOR;
    var box = el("div", "sb-message", {
      display: "flex", flexDirection: "column", alignItems: { start: "flex-start", end: "flex-end" }[item.align] || "center",
      backgroundColor: item.background || "#0b0b0b", padding: px(h * 0.35) + " " + px(h * 0.5),
    });
    var hang = 0;
    (item.lines && item.lines.length ? item.lines : [""]).forEach(function (line, i) {
      var t = ledText(line, h, color, ctx.font);
      var over = ledOverhang(line);
      // Room for accents over this line and under the one before it (the usual spacing already has a dot or two).
      var space = (i > 0 ? h * 0.4 : 0) + Math.max(0, over.up - 1) * h / 7 + hang;
      if (space > 0) t.style.marginTop = px(space);
      hang = Math.max(0, over.down - 1) * h / 7;
      box.appendChild(t);
    });
    return box;
  }

  // Height used for spacing rules: legend (letter) height, not the full height of shields or
  // arrows. MUTCD spacing is expressed in terms of letter heights, so a 36" shield next to 16"
  // legends must not inflate the gaps and margins.
  function spacingHeight(item) {
    if (!item) return 0;
    switch (item.type) {
      case "text": return item.height || DEFAULTS.textHeight;
      case "shield": return Math.min((item.height || DEFAULTS.shieldHeight) * 0.45, DEFAULTS.textHeight);
      case "symbol": return Math.min((item.height || DEFAULTS.shieldHeight) * 0.45, DEFAULTS.textHeight);
      case "arrow": return Math.min((item.height || DEFAULTS.arrowHeight) * 0.6, DEFAULTS.textHeight);
      case "row":
      case "column":
      case "panel":
      case "chip":
      case "tab":
        var h = 0;
        (item.items || []).forEach(function (c) { h = Math.max(h, spacingHeight(c)); });
        return h;
      default: return 0;
    }
  }

  // Tabs sit on top of the sign; panels are bands across its full width (at the top, between parts or at the
  // bottom, like an EXIT ONLY panel), or with "side": "left" / "right" down its full height on that edge (the black
  // HOV diamond panel). Both are top-level parts the sign lays out itself.
  function isTab(item) { return !!item && item.type === "tab"; }
  function isPanel(item) { return !!item && item.type === "panel"; }
  function isSidePanel(item) { return isPanel(item) && (item.side === "left" || item.side === "right"); }
  function inBody(item) { return !isTab(item) && !isPanel(item); }

  // <only>: indices of <item>.items to draw (a stretch of the sign's body between panels); all when absent.
  function renderContainer(item, ctx, horizontal, path, only) {
    var e = el("div", horizontal ? "sb-row" : "sb-stack");
    var align = { start: "flex-start", left: "flex-start", center: "center", end: "flex-end", right: "flex-end" }[item.align || (horizontal ? "center" : "start")];
    // A spread-out row ("between") fills the width of its column and puts the space between its parts; an "even"
    // row fills it too and centers each part in an equal share of it (dividers keep their own width).
    var spread = horizontal && (item.justify === "between" || item.justify === "even");
    if (horizontal) e.style.justifyContent = item.justify === "between" ? "space-between" : "flex-start";
    if (spread) e.style.alignSelf = "stretch";
    e.style.alignItems = align;
    var items = item.items || [];
    var previous = null;
    var even = horizontal && item.justify === "even";
    var last = null;
    items.forEach(function (child, i) {
      if (only && only.indexOf(i) < 0) return;
      var c = renderItem(child, ctx, path == null ? null : (path === "" ? String(i) : path + "." + i), horizontal);
      if (!c) return;
      // A part in a column can override the column's alignment ("place": start, center or end).
      if (!horizontal && child.place) c.style.alignSelf = { start: "flex-start", center: "center", end: "flex-end" }[child.place] || "auto";
      var gap = 0;
      if (previous) {
        // Gap between neighbors, scaled from the larger legend height of the pair.
        var ref = Math.max(spacingHeight(previous), spacingHeight(child));
        gap = child.gapBefore != null ? child.gapBefore
          : item.gap != null ? item.gap
          // Plates of a route marker sign are bolted to the post just apart.
          : ctx.bare ? DEFAULTS.shieldHeight * 0.04
          : ref * (horizontal ? DEFAULTS.itemGap : DEFAULTS.lineGap);
      }
      // A part's own margin ({ top, right, bottom, left } in sign units) adds to the gap before it.
      var m = child.margin || {};
      c.style.marginTop = px((horizontal ? 0 : gap) + (m.top || 0));
      c.style.marginLeft = px((horizontal ? gap : 0) + (m.left || 0));
      c.style.marginBottom = px(m.bottom || 0);
      c.style.marginRight = px((c.sbMarginRight || 0) + (m.right || 0));
      // The part's own margin in layout pixels (the editor's selection outline includes it).
      c.sbMargin = { top: (m.top || 0) * ppu, right: (m.right || 0) * ppu, bottom: (m.bottom || 0) * ppu, left: (m.left || 0) * ppu };
      previous = child;
      if (even) {
        var right = 0;
        if (child.type !== "divider") {
          var cell = el("div", null, {
            // Content width plus an equal share of the spare width: never narrower than its part, so a sign laid
            // out at its natural width does not collapse the cells.
            flexGrow: "1", flexShrink: "0", flexBasis: "auto", display: "flex", flexDirection: "row",
            justifyContent: "center", alignItems: align,
          });
          c.style.marginLeft = px(m.left || 0);
          cell.appendChild(c);
          c = cell;
        } else {
          c.style.marginLeft = px(gap / 2 + (m.left || 0));
          right = (c.sbMarginRight || 0) + (m.right || 0);
        }
        // Half the gap on this side, half on the previous part's side.
        if (child.type !== "divider") c.style.marginLeft = px(gap / 2);
        if (last && gap) last.el.style.marginRight = px(last.right + gap / 2);
        last = { el: c, right: right };
      }
      e.appendChild(c);
    });
    return e;
  }

  // <inRow>: the item sits in a row (a divider there is a vertical line between columns).
  function renderItem(item, ctx, path, inRow) {
    var e;
    if (ctx.bare && item && /^(text|arrow|symbol|diagram)$/.test(item.type) && !item.box) return tag(renderMarkerPlate(item, ctx, inRow), path);
    // Tabs belong to a sign's panel: on a route marker sign, one is a plate like any other.
    if (ctx.bare && item && item.type === "tab") return tag(renderChip(item, ctx, path), path);
    switch (item && item.type) {
      case "text": e = renderText(item, ctx); break;
      case "shield": e = renderShield(item, ctx); break;
      case "symbol": e = renderSymbol(item, ctx); break;
      case "arrow": e = renderArrow(item, ctx); break;
      case "row":
        e = renderContainer(item, ctx, true, path);
        // A spread-out row in another row (a panel's parts) takes the width left there: stretching only reaches across.
        if (inRow && (item.justify === "between" || item.justify === "even")) e.style.flexGrow = "1";
        break;
      case "column": e = renderContainer(item, ctx, false, path); break;
      case "chip": e = renderChip(item, ctx, path); break;
      case "diagram": e = renderDiagram(item, ctx); break;
      case "led": e = renderMessage(item, ctx); break;
      // A panel inside a row or column fills it (only the sign's own panels reach its edges).
      case "panel": e = renderPanel(item, ctx, path); e.style.alignSelf = "stretch"; break;
      case "spacer": e = el("div", null, { width: px(item.width || 0), height: px(item.height || 0) }); break;
      case "divider":
        e = el("div", null, inRow
          ? { alignSelf: "stretch", width: px(item.thickness || DEFAULTS.border), backgroundColor: item.color || ctx.fg }
          : { alignSelf: "stretch", height: px(item.thickness || DEFAULTS.border), backgroundColor: item.color || ctx.fg });
        break;
      default: return null;
    }
    return tag(e, path);
  }

  // Colors of a chip, panel or tab: its scheme (or custom colors), else the sign's legend and background swapped.
  function boxColors(item, ctx) {
    var s = item.scheme ? scheme(item.scheme) : { bg: ctx.fg, fg: ctx.bg };
    return { bg: item.background || s.bg, fg: item.foreground || s.fg };
  }

  // A text, arrow or symbol of a route marker sign on a plate of its own (NORTH, JCT, BUSINESS, an arrow), in the sign's
  // colors: as wide as the column it is in, so it matches the route plate it goes with ("place" makes it fit instead).
  function renderMarkerPlate(item, ctx, inRow) {
    var c = ctx.plate, line = DEFAULTS.border * 0.4;
    var h = item.type === "text" ? heightOf(item) : heightOf(item) * 0.5;
    var outer = el("div", "sb-marker", { display: "flex", flexDirection: "column", backgroundColor: c.bg, padding: px(line * 0.75), borderRadius: px(line * 2.5) });
    if (!inRow) outer.style.alignSelf = "stretch";
    var inner = el("div", null, {
      display: "flex", flexDirection: "row", alignItems: "center", justifyContent: "center", border: px(line) + " solid " + c.fg, borderRadius: px(line * 1.75),
      padding: px(h * 0.35) + " " + px(h * 0.4),
    });
    inner.appendChild(renderItem(item, { font: ctx.font, fg: c.fg, bg: c.bg }, null, true));
    outer.appendChild(inner);
    return outer;
  }

  // A small colored box with its own parts inside (a route patch, a TOLL or speed plate): it sets the background
  // and the legend color of everything in it. "span": "full" makes it as wide as its column.
  function renderChip(item, ctx, path) {
    var c = boxColors(item, ctx);
    var h = spacingHeight(item) || DEFAULTS.textHeight;
    var pad = item.padding != null ? item.padding : h * 0.3;
    var inner = renderContainer({ type: item.vertical ? "column" : "row", items: item.items || [], align: item.align }, { font: ctx.font, fg: c.fg, bg: c.bg, led: ctx.led }, !item.vertical, path);
    var e = el("div", "sb-chip", {
      display: "flex", flexDirection: "row", backgroundColor: c.bg, padding: px(pad * 0.7) + " " + px(pad),
      borderRadius: px(item.radius != null ? item.radius : h * 0.15),
    });
    if (item.border) e.style.border = px(item.borderWidth || DEFAULTS.border) + " solid " + (item.border === true ? c.fg : item.border);
    if (item.span === "full") {
      e.style.alignSelf = "stretch";
      e.style.justifyContent = { start: "flex-start", end: "flex-end" }[item.align] || "center";
    }
    e.appendChild(inner);
    return e;
  }

  // A band across the sign with its own parts in a row (an EXIT ONLY panel). Empty, it still shows as a strip so
  // parts can be dropped into it. <corners>: which of the sign's rounded corners it sits in ("top", "bottom").
  function renderPanel(item, ctx, path, corners, innerRadius) {
    var c = boxColors(item, ctx);
    var h = heightOf(item) || DEFAULTS.textHeight;
    var pad = item.padding != null ? item.padding : h * 0.35;
    var e = el("div", "sb-band", {
      backgroundColor: c.bg, padding: px(pad) + " " + px(pad * 2),
      display: "flex", flexDirection: "row", justifyContent: { start: "flex-start", end: "flex-end" }[item.align] || "center",
    });
    if (!(item.items || []).length) e.style.minHeight = px(DEFAULTS.textHeight * 0.9);
    if (corners && corners.top) {
      e.style.borderTopLeftRadius = px(corners.topLeft === false ? 0 : innerRadius);
      e.style.borderTopRightRadius = px(corners.topRight === false ? 0 : innerRadius);
    }
    if (corners && corners.bottom) {
      e.style.borderBottomLeftRadius = px(corners.bottomLeft === false ? 0 : innerRadius);
      e.style.borderBottomRightRadius = px(corners.bottomRight === false ? 0 : innerRadius);
    }
    var gap = item.gap != null ? item.gap : (spacingHeight(item) || h) * 0.75;
    var inner = renderContainer({ type: "row", items: item.items || [], gap: gap }, { font: ctx.font, fg: c.fg, bg: c.bg, led: ctx.led }, true, path);
    // The parts fill the band (so a spread-out row in it has room to spread), aligned as the panel says.
    inner.style.flexGrow = "1";
    inner.style.justifyContent = { start: "flex-start", end: "flex-end" }[item.align] || "center";
    e.appendChild(inner);
    return e;
  }

  // A tab on top of the sign (an exit number plaque): the sign's colors and border, open at the bottom.
  function renderTab(item, ctx, path, s, border, radius) {
    var c = item.scheme ? scheme(item.scheme) : s;
    var h = spacingHeight(item) || 10;
    var box = el("div", "sb-tab", {
      backgroundColor: c.bg, padding: px(border) + " " + px(border) + " 0px " + px(border),
      borderTopLeftRadius: px(radius), borderTopRightRadius: px(radius),
    });
    var inner = el("div", "sb-tab-inner", {
      borderStyle: "solid", borderColor: c.fg,
      borderTopWidth: px(border), borderLeftWidth: px(border), borderRightWidth: px(border), borderBottomWidth: "0px",
      borderTopLeftRadius: px(radius - border), borderTopRightRadius: px(radius - border),
      padding: px(h * 0.45) + " " + px(h * 0.7) + " " + px(h * 0.45) + " " + px(h * 0.7),
    });
    var font = (T.def.exitTab && T.def.exitTab.font) || ctx.font;
    inner.appendChild(renderContainer({ type: "row", items: item.items || [], align: "center" }, { font: font, fg: c.fg, bg: c.bg, led: ctx.led }, true, path));
    box.appendChild(inner);
    return tag(box, path);
  }

  // A panel down one side of the sign, its full height: its parts stacked and centered in it. <round>: its outer
  // corners { top, bottom } follow the border's inner edge (not under a tab).
  function renderSidePanel(item, ctx, path, round, innerRadius) {
    var c = boxColors(item, ctx);
    var h = heightOf(item) || DEFAULTS.textHeight;
    var pad = item.padding != null ? item.padding : h * 0.35;
    var e = el("div", "sb-band", {
      backgroundColor: c.bg, padding: px(pad), display: "flex", flexDirection: "column", justifyContent: "center",
    });
    if (!(item.items || []).length) e.style.minWidth = px(DEFAULTS.textHeight * 0.9);
    var left = item.side === "left";
    if (round.top) e.style[left ? "borderTopLeftRadius" : "borderTopRightRadius"] = px(innerRadius);
    if (round.bottom) e.style[left ? "borderBottomLeftRadius" : "borderBottomRightRadius"] = px(innerRadius);
    e.appendChild(renderContainer({ type: "column", items: item.items || [], align: item.align || "center" },
      { font: ctx.font, fg: c.fg, bg: c.bg, led: ctx.led }, false, path));
    return e;
  }

  // Minimum sign width for "at least N lanes", at the default 70% sign size less a little clearance: highway lanes
  // (the theme's lane width, 4 m) or the narrower lanes of local roads (3 m).
  function laneWidth(kind) {
    var meter = (T.def.units === "mm" ? 25.4 : 1) / 0.0254;
    var lane = kind === "local" ? 3 * meter : (T.def.laneWidth || 4 * meter);
    return (lane / 0.7) * 0.92;
  }

  function renderSign(doc) {
    useTheme(doc);
    // Custom colors ("background" / "foreground" as CSS colors) override the scheme.
    var base = scheme(doc.scheme);
    var s = { bg: doc.background || base.bg, fg: doc.foreground || base.fg };
    // A message board: a black LED panel in a dark frame; its legends are lit pixel lettering.
    var led = doc.board === "led";
    if (led) s = { bg: "#0b0b0b", fg: doc.foreground || LED_COLOR };
    var frame = led ? "#3c3f44" : s.fg;
    var border = doc.border != null ? doc.border : DEFAULTS.border;
    // Message boards are square boxes.
    var radius = led ? 0 : doc.cornerRadius != null ? doc.cornerRadius : DEFAULTS.cornerRadius;
    var items = doc.items || [];
    var legend = spacingHeight({ type: "column", items: items.filter(inBody) }) || DEFAULTS.textHeight;
    var margin = doc.margin != null ? doc.margin : legend * DEFAULTS.margin;
    var ctx = { font: doc.font || DEFAULTS.font, fg: s.fg, bg: s.bg, led: led };
    var minWidth = doc.minLanes ? doc.minLanes * laneWidth(doc.laneKind) : doc.minWidth;

    var sign = el("div", "sb-sign");

    // Route markers: no panel. Every part is a plate of its own on the post, with the background showing between them.
    // Chips without colors get the sign's (they swap the legend and background of what they are on).
    if (doc.board === "markers") {
      sign.appendChild(renderContainer({ type: "column", items: items, align: doc.align || "center", gap: doc.gap },
        { font: ctx.font, fg: s.bg, bg: s.fg, bare: true, plate: s }, false, ""));
      if (glowOnly) sign.style.visibility = "hidden";
      return sign;
    }

    // Tabs, grouped by side: left, center, right.
    var sides = { left: [], center: [], right: [] };
    items.forEach(function (item, i) {
      if (isTab(item)) sides[{ left: "left", start: "left", center: "center" }[item.align] || "right"].push(renderTab(item, ctx, String(i), s, border, radius));
    });
    if (sides.left.length + sides.center.length + sides.right.length > 0) {
      var tabRow = el("div", "sb-tab-row", { justifyContent: "flex-start" });
      var spacer = function () { return el("div", null, { flexGrow: "1" }); };
      sides.left.forEach(function (t) { tabRow.appendChild(t); });
      tabRow.appendChild(spacer());
      sides.center.forEach(function (t) { tabRow.appendChild(t); });
      tabRow.appendChild(spacer());
      sides.right.forEach(function (t) { tabRow.appendChild(t); });
      sign.appendChild(tabRow);
    }

    var panel = el("div", "sb-panel", {
      backgroundColor: led ? frame : s.bg, padding: px(border),
      borderRadius: px(radius),
    });
    // The corner under a tab at the sign's edge is square.
    if (sides.right.length) panel.style.borderTopRightRadius = "0px";
    if (sides.left.length) panel.style.borderTopLeftRadius = "0px";
    if (doc.width) panel.style.width = px(doc.width - border * 2);
    if (minWidth) panel.style.minWidth = px(minWidth - border * 2);

    var innerRadius = Math.max(radius - border, 0);
    var inner = el("div", "sb-panel-inner", {
      borderStyle: "solid", borderColor: frame, borderWidth: px(border), borderRadius: px(innerRadius),
    });
    if (sides.right.length) inner.style.borderTopRightRadius = "0px";
    if (sides.left.length) inner.style.borderTopLeftRadius = "0px";
    if (led) inner.style.backgroundColor = s.bg;

    // Side panels run down the sign's edges; the rest of it goes between them.
    var sideLeft = [], sideRight = [];
    items.forEach(function (item, i) { if (isSidePanel(item)) (item.side === "left" ? sideLeft : sideRight).push(i); });
    var body = inner;
    if (sideLeft.length || sideRight.length) {
      inner.style.flexDirection = "row";
      body = el("div", "sb-stack", { flexGrow: "1" });
    }
    var sidePanel = function (i) {
      var left = items[i].side === "left";
      var round = { top: !(left ? sides.left : sides.right).length, bottom: true };
      return tag(renderSidePanel(items[i], ctx, String(i), round, Math.max(innerRadius - border, 0)), String(i));
    };
    sideLeft.forEach(function (i) { inner.appendChild(sidePanel(i)); });
    if (body !== inner) inner.appendChild(body);
    sideRight.forEach(function (i) { inner.appendChild(sidePanel(i)); });

    // The body runs in stretches between panels; each stretch has the sign's margin around it.
    var drawn = [];
    items.forEach(function (item, i) { if (!isTab(item) && !isSidePanel(item)) drawn.push(i); });
    var stretch = [];
    var first = true;
    var flush = function () {
      if (!stretch.length) return;
      var content = renderContainer({ type: "column", items: items, align: doc.align || "start" }, ctx, false, "", stretch);
      content.style.padding = px(margin);
      if (doc.height && first) content.style.minHeight = px(doc.height - border * 4 - margin * 2);
      body.appendChild(content);
      stretch = [];
      first = false;
    };
    drawn.forEach(function (i, k) {
      if (!isPanel(items[i])) { stretch.push(i); return; }
      flush();
      // Corners against a side panel are square.
      var corners = {
        top: k === 0, bottom: k === drawn.length - 1,
        topLeft: !sides.left.length && !sideLeft.length, topRight: !sides.right.length && !sideRight.length,
        bottomLeft: !sideLeft.length, bottomRight: !sideRight.length,
      };
      // The panel sits inside the legend border, so its corners follow that border's inner edge.
      body.appendChild(tag(renderPanel(items[i], ctx, String(i), corners, Math.max(innerRadius - border, 0)), String(i)));
      first = false;
    });
    flush();
    panel.appendChild(inner);
    sign.appendChild(panel);
    if (glowOnly) sign.style.visibility = "hidden";
    return sign;
  }

  // Public API, shared by the bake page and the in-game editor preview.
  window.SignRenderer = {
    // Returns a detached element for the design. options.annotate tags elements with data-sb-path.
    render: function (doc, pixelsPerInch, options) {
      ppi = pixelsPerInch || 3;
      annotate = !!(options && options.annotate);
      try { return renderSign(doc || {}); } finally { annotate = false; }
    },
    registerTheme: registerTheme,
    registerLibrary: registerLibrary,
    themes: THEMES,
    libraries: LIBS,
    // The arrow styles a theme offers, or those of the library <library> (an arrow borrowing it), for the editor:
    // [{ id, label, title, perRow, directions, box }]. <box> is a square that fits every direction of the style (so
    // its icons share one scale). <formatVersion> is no longer used (every design draws with the theme's arrows).
    arrowStyles: function (themeId, formatVersion, library) {
      useTheme({ theme: themeId });
      var borrowed = library && LIBS[library] ? library : null;
      return arrowCategories(borrowed).map(function (c) {
        var directions = c.order.filter(function (d) { return c.ways[d]; });
        var x0 = 1e9, y0 = 1e9, x1 = -1e9, y1 = -1e9;
        directions.forEach(function (d) {
          var v = arrowGeometry(c.id === "standard" ? "" : c.id, d, borrowed).viewBox;
          x0 = Math.min(x0, v[0]); y0 = Math.min(y0, v[1]); x1 = Math.max(x1, v[0] + v[2]); y1 = Math.max(y1, v[1] + v[3]);
        });
        var size = Math.max(x1 - x0, y1 - y0);
        return {
          id: c.id === "standard" ? "" : c.id, label: c.label, title: c.title, perRow: c.perRow, directions: directions,
          box: [(x0 + x1) / 2 - size / 2, (y0 + y1) / 2 - size / 2, size, size],
        };
      });
    },
    // One arrow's outline in a theme (or borrowed from <library>): { d, transform, viewBox }.
    arrowGeometry: function (themeId, style, direction, formatVersion, library) {
      useTheme({ theme: themeId });
      return arrowGeometry(style, direction, library);
    },
    // The theme's own symbol libraries (no arrow-only entries), most important first.
    symbolLibraries: function (themeId) {
      useTheme({ theme: themeId });
      return themeLibs().filter(function (l) { return !l.only && l.lib.symbols; }).map(function (l) { return l.lib.id; });
    },
  };

  // <glow>: draw only what is lit at night (LED lettering), laid out exactly like the sign itself.
  window.hsRender = function (doc, pixelsPerInch, glow) {
    ppi = pixelsPerInch || 3;
    var root = document.getElementById("root");
    while (root.firstChild) root.removeChild(root.firstChild);
    glowOnly = !!glow;
    try {
      root.appendChild(renderSign(doc || {}));
      window.hsLastError = null;
    } catch (e) {
      window.hsLastError = String(e && e.stack || e);
      var err = el("div", "sb-error");
      err.textContent = "Render error: " + window.hsLastError;
      root.appendChild(err);
    } finally {
      glowOnly = false;
    }
    window.hsRenderCount = (window.hsRenderCount || 0) + 1;
  };

  // URL form: renderer.html#<ppi>|<url-encoded JSON>. Used by the game as a fallback when
  // ExecuteScript does not repaint, and handy for previewing in a desktop browser.
  function renderFromHash() {
    if (location.hash.length <= 1) return;
    try {
      // Gameface percent-encodes the whole hash (including the "|"), browsers do not: decode first.
      var body = decodeURIComponent(location.hash.substring(1));
      var bar = body.indexOf("|");
      var scale = bar > 0 ? parseFloat(body.substring(0, bar)) : 3;
      window.hsRender(JSON.parse(bar > 0 ? body.substring(bar + 1) : body), scale);
    } catch (e) {
      window.hsLastError = "hash: " + e;
    }
  }
  renderFromHash();
  window.addEventListener("hashchange", renderFromHash);
})();
