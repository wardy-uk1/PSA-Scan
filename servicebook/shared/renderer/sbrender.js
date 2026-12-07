/*
 * ServiceBook document renderer
 * -----------------------------
 * Turns a Citroën documentation record (docs/<ref>.json) into HTML.
 * Shared by the Android and Windows apps (and usable on the web).
 *
 * Documents are trees of [tag, attrs, children] nodes. Text is mostly stored
 * as phrase codes that are looked up in a per-model dictionary (dict/<lang>.json),
 * so the same document reads in any language the dictionary covers.
 *
 * Four document kinds exist:
 *   gam – repair procedures       pr  – parts (exploded diagram + part list)
 *   bdt – labour times            inc – technical bulletins
 *
 * Usage:
 *   var out = SBRender.render(docJson, {
 *     dict: dictJson,                         // dict/en_GB.json
 *     selection: { ldp, lcdv: [...], groups: [...], undecided: [...] },
 *     imageUrl: function (path) { ... }       // path like "/AC/img/pr/…jpg"
 *   });
 *   out.title, out.html, out.applicability, out.nature
 */
(function (root) {
  'use strict';

  // Dictionary sections.
  var D = {
    NATURE: 1, ORGAN: 2, SITUATION: 3, COLOUR: 6, MATERIAL: 7, PART_TITLE: 8, PHRASE: 9,
    PART_NAME: 10, ORGAN2: 12, WORD: 13, LCDV: 14, MODEL: 15, SUPPLIER: 17,
    LINE_NOTE: 21, PAGE_NOTE: 22, FUNCTION: 37, UI: 38, LCDV_SHORT: 114
  };

  // ---------------------------------------------------------------- helpers --

  function toNode(raw) {
    if (typeof raw === 'string') return raw;
    return { tag: raw[0], attrs: raw[1] || {}, kids: (raw[2] || []).map(toNode) };
  }
  function isEl(n) { return typeof n !== 'string'; }
  function child(n, tag) {
    if (!n) return undefined;
    for (var i = 0; i < n.kids.length; i++) if (isEl(n.kids[i]) && n.kids[i].tag === tag) return n.kids[i];
  }
  function children(n, tag) {
    return n ? n.kids.filter(function (k) { return isEl(k) && k.tag === tag; }) : [];
  }
  function elements(n) { return n.kids.filter(isEl); }
  function text(n) { return typeof n === 'string' ? n : n.kids.map(text).join(''); }
  function esc(s) {
    return String(s == null ? '' : s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
  }
  function escBr(s) { return esc(s).replace(/&lt;br\s*\/?&gt;/gi, '<br>'); }
  function capitalise(s) { return s ? s.charAt(0).toLocaleUpperCase() + s.slice(1) : s; }

  function Dict(json) {
    json = json || {};
    this.get = function (section, code) {
      var s = json[String(section)];
      return s ? s[code] : undefined;
    };
  }
  Dict.prototype.word = function (code) { return (this.get(D.WORD, code) || code).replace(/'/g, '’'); };
  Dict.prototype.lcdv = function (code) { return this.get(D.LCDV, code) || code; };

  // Expand a <phrase code=…> with its <param> children substituted for *1, *2…
  function phrase(node, dict, section) {
    var code = node.attrs.code || '';
    var tpl = dict.get(section || D.PHRASE, code);
    if (tpl === undefined) return '[' + code + ']';
    var params = children(node, 'param').map(text);
    var out = tpl.replace(/'/g, '’').replace(/\*(\d+)/g, function (_, n) {
      var p = params[Number(n) - 1];
      return p === undefined || p === '/' ? '' : p;
    });
    return capitalise(out);
  }

  function applOf(node) {
    var a = child(node, 'appl');
    return a ? a.kids.map(function (k) { return typeof k === 'string' ? k : ''; }).join('').trim() : undefined;
  }

  // ---------------------------------------------------------- applicability --
  // Applicability strings look like {(?1CH5)(B0FBM)}{(?1CH5)(B0FBF)[B0DCL]}…
  // Each {…} is one alternative; every term inside it must hold.

  function parseAppl(str) {
    var alts = [];
    (String(str || '').match(/\{[^{}]*\}/g) || []).forEach(function (block) {
      var terms = [];
      var body = block.slice(1, -1).replace(/\[([^\]]*)\]/g, function (_, raw) { terms.push({ kind: 'except', raw: raw }); return ''; });
      (body.match(/\(([^()]*)\)/g) || []).forEach(function (t) {
        var p = t.slice(1, -1).trim();
        if (!p) return;
        var c = p.charAt(0), rest = p.slice(1);
        if (c === '?') terms.push({ kind: 'ldp', code: rest, not: false });
        else if (c === '!') terms.push({ kind: 'ldp', code: rest, not: true });
        else if (c === '%') terms.push({ kind: 'explicit', code: rest });
        else if (c === '@') terms.push({ kind: 'group', code: rest });
        else if (c === '|') terms.push({ kind: 'fitment', code: rest });
        else if (c === '~') terms.push({ kind: 'age', years: rest });
        else if (c === '#' || c === '$') terms.push({ kind: 'period', pr: c === '$', raw: rest });
        else if (c === '[') terms.push({ kind: 'except', raw: p.slice(1, -1) });
        else if (c === '*') terms.push({ kind: 'any' });
        else if (/^[A-Z0-9]{3,6}$/i.test(p)) terms.push({ kind: 'lcdv', code: p });
        else terms.push({ kind: 'raw', raw: p });
      });
      alts.push(terms);
    });
    return alts;
  }

  function exceptCodes(raw) {
    return (parseAppl('{' + raw + '}')[0] || []).filter(function (t) {
      return t.kind === 'lcdv' || t.kind === 'explicit' || t.kind === 'group';
    });
  }

  function lcdvMap(sel) {
    var m = {};
    (sel.lcdv || []).forEach(function (v) { m[v.slice(0, 3)] = v; });
    return m;
  }
  function has(list, x) { return !!list && list.indexOf(x) >= 0; }

  // Alternatives that can apply to the selected car.
  function matchingAlts(str, sel) {
    var chosen = lcdvMap(sel);
    return parseAppl(str).filter(function (terms) {
      return terms.every(function (t) {
        if (t.kind === 'ldp') return t.not ? t.code !== sel.ldp : t.code === sel.ldp;
        if (t.kind === 'lcdv') { var v = chosen[t.code.slice(0, 3)]; return v === undefined || v === t.code; }
        if (t.kind === 'group') return !sel.groups || has(sel.groups, t.code);
        if (t.kind === 'except') {
          return !exceptCodes(t.raw).some(function (e) {
            if (e.kind === 'lcdv') return chosen[e.code.slice(0, 3)] === e.code;
            if (e.kind === 'group') return has(sel.groups, e.code) && !has(sel.undecided, e.code);
            return false;
          });
        }
        return true;
      });
    });
  }

  function applies(str, sel) {
    return !sel || parseAppl(str).length === 0 || matchingAlts(str, sel).length > 0;
  }

  var PERIOD_KIND = { 1: 'OPR', 5: 'DATE', 6: 'MOTEUR', 7: 'BOITE', 8: 'PONT', 9: 'CAISSE', 10: 'DAM' };

  // Human-readable applicability, leaving out what the selected car already fixes.
  function describeAppl(str, sel, dict, opts) {
    if (!sel) return str || '';
    opts = opts || {};
    var chosen = lcdvMap(sel);
    var parts = matchingAlts(str, sel).map(function (terms) {
      var codes = [], periods = [], excepts = [], age = '';
      terms.forEach(function (t) {
        if (t.kind === 'lcdv' && !(t.code.slice(0, 3) in chosen)) codes.push(dict.lcdv(t.code));
        else if (t.kind === 'explicit') codes.push(dict.lcdv(t.code));
        else if (t.kind === 'group' && (opts.groupLabels || has(sel.undecided, t.code))) codes.push(dict.lcdv(t.code));
        else if (t.kind === 'period') {
          var f = t.raw.split(',');
          var p = t.pr ? f : [f[0], f[1], f[0], f[2]];
          var s = '';
          if (p[1]) s += dict.word('DEPUIS') + ' ' + dict.word(PERIOD_KIND[p[0]] || 'DATE') + ' ' + p[1];
          if (p[3]) s += (s ? ' ' : '') + dict.word('JUSQUA') + ' ' + dict.word(PERIOD_KIND[p[2]] || 'DATE') + ' ' + p[3];
          if (s) periods.push(s);
        } else if (t.kind === 'except') {
          var ex = exceptCodes(t.raw).filter(function (e) {
            if (e.kind === 'lcdv') return !(e.code.slice(0, 3) in chosen) || chosen[e.code.slice(0, 3)] === e.code;
            if (e.kind === 'group') return sel.undecided ? has(sel.undecided, e.code) : true;
            return true;
          }).map(function (e) { return dict.lcdv(e.code); });
          if (ex.length) excepts.push(ex.join(' ' + dict.word('OU') + ' '));
        } else if (t.kind === 'age') age = dict.word('AGE') + ' >= ' + t.years;
      });
      var s = codes.join(' ' + dict.word('ET') + ' ');
      if (periods.length) {
        var per = periods.join(' ' + dict.word('OU') + ' ');
        s = opts.periodFirst ? per + (s ? ' ' + dict.word('ET') + ' ' + s : '') : s + (s ? ' ' : '') + per;
      }
      excepts.forEach(function (e) { s += ' ' + dict.word('SAUF') + ' ' + e; });
      if (age) s += (s ? ' ' + dict.word('ET') + ' ' : '') + age;
      return s.trim();
    });
    return parts.some(Boolean) ? parts.join(' ' + dict.word('OU') + ' ').trim() : '';
  }

  // Applicability for bulletins: just the model and fixed choices.
  function describeModels(str, sel, dict) {
    var fixed = lcdvMap(sel);
    return matchingAlts(str, sel).map(function (terms) {
      return terms.reduce(function (acc, t) {
        if (t.kind === 'ldp' && !t.not) acc.push(dict.get(D.MODEL, t.code) || t.code);
        else if (t.kind === 'lcdv' && t.code.slice(0, 3) in fixed) acc.push(dict.lcdv(t.code));
        return acc;
      }, []).join(' ' + dict.word('ET') + ' ');
    }).filter(Boolean).join(' ' + dict.word('OU') + ' ');
  }

  // ------------------------------------------------------- text & blocks --

  function Writer(ctx, opts) {
    this.ctx = ctx;
    this.dict = ctx.dict;
    this.opts = opts || {};
    this.figure = 0;
    this.numbers = [];
  }

  Writer.prototype.inline = function (n) {
    var self = this;
    return n.kids.map(function (k) {
      if (!isEl(k)) return k.trim() ? esc(k) : '';
      switch (k.tag) {
        case 'phrase': return esc(phrase(k, self.dict));
        case 'sep': return esc(text(k));
        case 'textlibr': return escBr(text(k));
        case 'lienphrase': return '<a href="#" data-docref="' + esc(k.attrs['cod-info'] || '') + '" class="lienHyperTexte">' + self.inline(k) + '</a>';
        case 'param': return '';
        default: return self.inline(k);
      }
    }).join('');
  };

  Writer.prototype.sentence = function (n) {
    var html = this.inline(n);
    var plain = html.replace(/<[^>]+>/g, '');
    return plain.trim() && !/[.:;!?]\s*$/.test(plain) ? html + '.' : html;
  };

  Writer.prototype.appl = function (str) {
    return this.ctx.selection ? describeAppl(str, this.ctx.selection, this.dict, { periodFirst: this.opts.periodFirst }) : str;
  };

  var CELL_BLOCKS = { img: 1, par: 1, lis: 1, rem: 1, tab: 1 };

  Writer.prototype.cell = function (n) {
    var self = this;
    if (!n.kids.some(function (k) { return isEl(k) && CELL_BLOCKS[k.tag]; })) return this.inline(n);
    var out = '', run = [];
    function flush() { if (run.length) { out += self.inline({ tag: 'x', attrs: {}, kids: run }); run = []; } }
    n.kids.forEach(function (k) {
      if (isEl(k) && CELL_BLOCKS[k.tag]) { flush(); out += self.block(k); } else run.push(k);
    });
    flush();
    return out;
  };

  Writer.prototype.blocks = function (nodes) {
    var self = this;
    return nodes.map(function (k) { return self.block(k); }).join('');
  };

  Writer.prototype.image = function (n) {
    var name = n.attrs.name || '';
    var id = name + '_' + (++this.figure);
    var src = this.ctx.imageUrl(n.attrs.path || '');
    return '<figure class="sb-figure" id="' + esc(id) + '_div">' +
      '<a href="' + esc(src) + '" data-figure="1"><img src="' + esc(src) + '" class="image" loading="lazy" alt=""' +
      (n.attrs.width ? ' width="' + esc(n.attrs.width) + '"' : '') +
      (n.attrs.height ? ' height="' + esc(n.attrs.height) + '"' : '') + ' id="' + esc(id) + '"></a>' +
      '<figcaption class="fig">' + esc(this.dict.word('FIGURE')) + ' : <span class="img_numfich">' + esc(name) + '</span></figcaption></figure>';
  };

  Writer.prototype.block = function (n) {
    var self = this, d = this.dict;
    switch (n.tag) {
      case 'part': {
        var a = applOf(n);
        if (a && this.ctx.selection && !applies(a, this.ctx.selection)) return '';
        return '<div class="part"><div class="applMicro">' + esc(a ? this.appl(a) : '') + '</div><div class="clsExpanded">' +
          this.blocks(elements(n).filter(function (k) { return k.tag !== 'appl'; })) + '</div></div>';
      }
      case 'txt': case 'cha': case 'document': case 'tete': case 'pied':
        return this.blocks(elements(n));
      case 'cha1': case 'cha2': case 'cha3': {
        var lvl = Number(n.tag.slice(3));
        var head = child(n, 'sti' + lvl), label = child(n, 'label');
        var order = (head && head.attrs.numeroOrdre) || '0';
        this.numbers = this.numbers.slice(0, lvl - 1);
        this.numbers[lvl - 1] = Number(order.split('.').pop() || '0');
        var num = (order.indexOf('.') >= 0 ? order : this.numbers.slice(0, lvl).join('.')) + '.';
        var title = head ? '<div class="' + n.tag + '">' + (label ? '<a name="' + esc(label.attrs.name || '') + '"></a>' : '') +
          '<div class="sti' + lvl + '">' + num + ' ' + this.inline(head) + '</div></div>' : '';
        return title + this.blocks(elements(n).filter(function (k) { return k.tag !== 'sti' + lvl && k.tag !== 'label'; }));
      }
      case 'par': return '<div class="par">' + this.sentence(n) + '</div>';
      case 'rem': return '<div class="rem">' + this.blocks(elements(n)) + '</div>';
      case 'imp': case 'att': case 'not': {
        var w = n.tag === 'imp' ? 'IMP' : n.tag === 'att' ? 'ATT' : 'NOTA';
        return '<div class="' + n.tag + '"><span class="maj">' + esc(d.word(w)) + '</span> : ' + this.sentence(n) + ' </div>';
      }
      case 'lis': {
        var intro = child(n, 'tli');
        var lead = intro ? this.inline(intro).replace(/\s+$/, '') : '';
        var items = children(n, 'eli').map(function (e) { return '<li>' + self.inline(e) + '</li>'; }).join('');
        return '<div class="tli">' + lead + (lead && !/:$/.test(lead) ? ' : ' : '') + '<ul>' + items + '</ul></div>';
      }
      case 'tab': {
        var cols = esc(n.attrs.nbrecol || '1');
        var th = child(n, 'tete'), tf = child(n, 'pied');
        var rows = children(n, 'tblrow').map(function (r) {
          return '<tr valign="top">' + children(r, 'tblcell').map(function (c) {
            return '<td colspan="' + esc(c.attrs.colspan || '1') + '" rowspan="' + esc(c.attrs.rowspan || '1') + '">' + self.cell(c) + '</td>';
          }).join('') + '</tr>';
        }).join('');
        return '<div class="tableau"><table class="tableauAC">' +
          (th ? '<thead><tr><th class="tete" colspan="' + cols + '">' + this.inline(th) + '</th></tr></thead>' : '') +
          '<tbody>' + rows + '</tbody>' +
          (tf ? '<tfoot><tr><td class="pied" colspan="' + cols + '">' + this.inline(tf) + '</td></tr></tfoot>' : '') + '</table></div>';
      }
      case 'img': return this.image(n);
      case 'label': return '<a name="' + esc(n.attrs.name || '') + '"></a>';
      case 'phrase': case 'sep': case 'textlibr': case 'lienphrase':
        return '<div class="par">' + this.inline({ tag: 'x', attrs: {}, kids: [n] }) + '</div>';
      default:
        return '<div class="' + esc(n.tag) + '">' + this.blocks(elements(n)) + '</div>';
    }
  };

  function header(ref, titleHtml, applText) {
    return '<header class="sb-head"><div class="sb-ref">' + esc(ref) + '</div><h1 class="sb-title">' + titleHtml + '</h1>' +
      (applText ? '<div class="sb-appl">' + esc(applText) + '</div>' : '') + '</header>';
  }

  // ----------------------------------------------------- repair procedure --
  function renderProcedure(doc, ctx) {
    var g = child(doc, 'gam') || child(doc, 'inc') || doc;
    var w = new Writer(ctx);
    var t = child(g, 'titre'), a = child(g, 'appl');
    var body = w.blocks(elements(g).filter(function (k) { return ['titre', 'appl', 'schematique', 'thesaurus'].indexOf(k.tag) < 0; }));
    return header(ctx.ref, t ? w.inline(t) : '', a ? w.appl(text(a).trim()) : '') + '<div class="section_corps" id="content">' + body + '</div>';
  }

  // ------------------------------------------------------------------ parts --
  function renderParts(doc, ctx) {
    var m = child(doc, 'mpr');
    if (!m) return '';
    var d = ctx.dict, at = m.attrs, sel = ctx.selection;
    var fich = at.numfich || '';
    var date = at.maj && at.maj.length === 8 ? at.maj.slice(6, 8) + '/' + at.maj.slice(4, 6) + '/' + at.maj.slice(2, 4) : (at.maj || '');
    var titleId = (child(m, 'sti') || { attrs: {} }).attrs.ident || '';
    var title = d.get(D.PART_TITLE, titleId) || titleId;
    var applStr = applOf(m) || '';
    var appl = sel ? describeAppl(applStr, sel, d) : applStr;
    var pic = child(m, 'img');
    var picUrl = pic ? ctx.imageUrl('/AC' + (pic.attrs.path || '')) : '';

    var supp = child(m, 'enssup'), suppText = '';
    if (supp) {
      var fo = child(supp, 'fourn'), rd = child(supp, 'refd');
      suppText = [fo ? (d.get(D.SUPPLIER, text(fo).replace(/\s+/g, '')) || text(fo).trim()) : '', rd ? text(rd).trim() : ''].filter(Boolean).join(' ');
    }
    var pageNote = child(m, 'obspage');
    var note = pageNote ? escBr(d.get(D.PAGE_NOTE, pageNote.attrs.ident || '') || '') : '';

    var areas = children(m, 'repere').map(function (rep) {
      return children(rep, 'interactivite').map(function (it) {
        return children(it, 'area').map(function (ar) {
          return '<area shape="' + esc(ar.attrs.shape || 'circle') + '" coords="' + esc(ar.attrs.coords || '') + '" href="#" data-repere="' + esc(rep.attrs.rep || '') + '">';
        }).join('');
      }).join('');
    }).join('');

    var rows = '';
    children(m, 'repere').forEach(function (rep) {
      var count = 0, lastCode;
      children(rep, 'pr').forEach(function (pr) {
        var first = count === 0;
        var newName = first || pr.attrs.codesi !== lastCode;
        var fits = children(pr, 'pmont').filter(function (pm) { var s = applOf(pm); return !s || !sel || applies(s, sel); });
        if (!fits.length) {
          if (children(pr, 'pmont').length) return;
          fits.push({ tag: 'pmont', attrs: {}, kids: [] });
        }
        count++; lastCode = pr.attrs.codesi;
        var repl = children(pr, 'prremp');
        var name = d.get(D.PART_NAME, pr.attrs.codesi || '') || pr.attrs.codesi || '';
        var desc = children(child(pr, 'descomp') || { kids: [] }, 'lib').map(function (l) { return esc(text(l)); }).join(' ');
        var fitted = children(child(pr, 'reporg') || { kids: [] }, 'monte').map(function (x) { return text(x).trim(); }).filter(Boolean);
        var fittedHtml = fitted.length ? '<div class="monte"> ' + esc(d.word('REPERE')) + ' ' + esc(fitted.join(' ')) + '</div>' : '';

        fits.forEach(function (pm, i) {
          var pa = applOf(pm);
          var paText = pa && sel ? describeAppl(pa, sel, d) : '';
          var lineNote = children(pm, 'obsligne').map(function (o) { return d.get(D.LINE_NOTE, o.attrs.ident || '') || ''; }).join(' ');
          var extra = children(pm, 'complpr').map(function (c) {
            return (c.attrs.matiere ? '<div class="matiere">' + esc(d.get(D.MATERIAL, c.attrs.matiere) || '') + ' - ' + esc(c.attrs.matiere) + '</div>' : '') +
              (c.attrs.couleur ? '<div class="matiere">' + esc(c.attrs.couleur) + ' - ' + esc(d.get(D.COLOUR, c.attrs.couleur) || '') + '</div>' : '');
          }).join('');
          var suppliers = children(pm, 'reffour').map(function (r) {
            var f = child(r, 'four'), ra = child(r, 'refa');
            var code = f ? text(f).replace(/\s+/g, '') : '';
            return '<div class="reffour">' + esc(code ? (d.get(D.SUPPLIER, code) || text(f).trim()) : '') + ' - ' + esc(ra ? text(ra).trim() : '') + '</div>';
          }).join('');
          var also = [];
          children(pm, 'nlcfr').forEach(function (nl) {
            nl.kids.forEach(function (k) { if (isEl(k) && (k.tag === 'monte' || k.tag === 'livre')) { var s = text(k).trim(); if (s) also.push(s); } });
          });
          var alsoHtml = also.length ? '<div class="monte"> ' + esc(d.word('REPERE')) + ' ' + esc(also.join(' ')) + '</div>' : '';
          var gap = first && i === 0 ? '<div class="desi"><br></div>' : '';
          // data-pn: the part number without spaces, for copying and shop searches
          var pnAttr = function (v) { var n = String(v || '').replace(/\s+/g, ''); return n ? ' data-pn="' + esc(n) + '" title="Click to copy"' : ''; };
          var refCol = i === 0 ? gap + '<div class="' + (repl.length ? 'pravecprremp' : 'prsansprremp') + '"' + pnAttr(pr.attrs.refpg) + '>' + esc(pr.attrs.refpg || '') + '</div>' +
            repl.map(function (r, j) { return '<div class="prremp"' + pnAttr(r.attrs.refpg) + '>' + (j === 0 ? 'RP ' : '') + esc(r.attrs.refpg || '') + '</div>'; }).join('') +
            (pr.attrs.obsnfp ? '<div class="obsnfp">' + esc(pr.attrs.obsnfp) + '</div>' : '') : '';
          var qtyCol = gap + '<div class="coef">' + esc(pm.attrs.coef || '') + '</div>' +
            repl.map(function (r) { return '<div class="coef">' + esc(r.attrs.coef || '') + '</div>'; }).join('');
          var side = pr.attrs.cote ? '<div class="cote">' + esc(d.word(pr.attrs.cote)) + '</div>' : '';
          var descCol = (newName && i === 0 ? '<div class="desi">' + esc(name) + '</div>' : '') + side + '<div class="descomp">' + desc + '</div>' +
            (i === 0 ? fittedHtml : '') + alsoHtml + extra + suppliers +
            '<div class="microappl">' + (paText ? '- ' + esc(paText) : '') + '</div><div class="obsligne">' + esc(lineNote) + '</div>';
          var row = '<tr data-repere="' + esc(rep.attrs.rep || '') + '"><td class="colrepere">' + (i === 0 ? '<div class="repere">' + (first ? esc(rep.attrs.rep || '') : '') + '</div>' : '') +
            '</td><td class="colref">' + refCol + '</td><td class="colcoef">' + qtyCol + '</td><td class="coldesi">' + descCol + '</td></tr>';
          rows += '<table class="' + (first ? 'tablepr' : 'tableprsamerepere') + '" ref="' + esc(pr.attrs.ref || '') + '"><tbody>' + row + '</tbody></table>';
        });
      });
    });

    var ref = esc(at.catal || '') + ' ' + esc(at.grp2 || '') + ' ' + esc(fich);
    return '<header class="sb-head"><div class="sb-ref">' + esc(date) + ' · ' + ref + '</div><h1 class="sb-title">' + esc(title) + '</h1>' +
      (suppText ? '<div class="enssup">' + esc(suppText) + '</div>' : '') +
      (appl ? '<div class="sb-appl">' + esc(appl) + '</div>' : '') + (note ? '<div class="obspage">' + note + '</div>' : '') + '</header>' +
      '<div class="sb-parts"><div class="sb-diagram"><img id="idImage" class="image" src="' + esc(picUrl) + '" usemap="#hotspots" alt="">' +
      '<map name="hotspots">' + areas + '</map></div>' +
      '<div id="content" class="contentpr sb-partlist">' + rows + '</div></div>';
  }

  // ----------------------------------------------------------- labour times --
  function renderTimes(doc, ctx) {
    var b = child(doc, 'bdt');
    if (!b) return '';
    var d = ctx.dict, sel = ctx.selection, groups = (sel && sel.groups) || [];
    var page = b.attrs['cod-page'] || '';
    var title = d.get(D.ORGAN2, page) || d.get(D.ORGAN, page) || page;
    var groupHits = groups.length ? parseAppl(applOf(b) || '').reduce(function (acc, alt) {
      alt.forEach(function (t) { if (t.kind === 'group' && has(groups, t.code)) acc.push(t.code); });
      return acc;
    }, []) : [];
    var groupLabel = groupHits.length ? d.lcdv(groupHits[0]) : '';
    function opName(n) {
      return [d.get(D.NATURE, n.attrs['code-nat'] || ''), d.get(D.ORGAN, n.attrs['code-org'] || ''), d.get(D.SITUATION, n.attrs['code-sit'] || '')].filter(Boolean).join(' ');
    }
    function pickTime(n) {
      var vals = children(n, 'valtemps');
      if (!sel) return vals[0] ? { v: vals[0] } : undefined;
      for (var i = 0; i < vals.length; i++) {
        var s = applOf(vals[i]);
        if (!s) return { v: vals[i] };
        var alts = matchingAlts(s, sel);
        if (alts.length) {
          var g = alts[0].filter(function (t) { return t.kind === 'group'; })[0];
          return { v: vals[i], group: g && g.code };
        }
      }
    }
    function W(code) { return esc(d.word(code)); }
    function blank(cls, title) {
      return '<tr><td class="operationCol"><div class="' + cls + '">' + title + '</div></td><td></td><td></td><td></td></tr>';
    }
    var rows = '';
    function addRow(n, kind) {
      var pick = pickTime(n);
      if (!pick) return;
      var t = child(pick.v, 'temps') || { attrs: {} };
      var main = kind === 'ip';
      rows += '<tr class="sb-op ' + (main ? 'sb-op-main' : 'sb-op-extra') + '"><td class="operationCol"><div class="' + kind + '_label">' + esc(opName(n)) + '</div>' +
        (main && pick.group ? '<div class="applMicro">' + esc(d.lcdv(pick.group)) + '</div>' : '') +
        '</td><td class="codeCol">' + esc(n.attrs['code-mo'] || '') + '</td><td class="tauxCol">' + esc(t.attrs.taux || '') +
        '</td><td class="tempsCol">' + esc(t.attrs.tmpstot || '') + '</td></tr>';
      if (!main) return;
      var incl = children(pick.v, 'ipcomp'), supp = children(pick.v, 'ipsuppl');
      if (incl.length) {
        rows += blank('ipcomp_title', W('COMPRENANT') + ' :');
        incl.forEach(function (c) { rows += blank('ipcomp_label', esc(opName(c))); });
      }
      if (supp.length) {
        rows += blank('ipsuppl_title', W('SUPPLEMENT'));
        supp.forEach(function (s) { addRow(s, 'ipsuppl'); });
      }
    }
    var ops = children(b, 'ip');
    ops.forEach(function (op) { addRow(op, 'ip'); });
    return header(ctx.ref, esc(title), groupLabel) + '<div class="section_corps" id="content">' +
      ops.map(function (op) { return '<a name="' + esc(op.attrs['code-mo'] || '') + '"></a>'; }).join('') +
      '<table class="moTable sb-times"><thead><tr><th class="operationCol">' + W('OPERATION') + '</th><th class="codeCol">' + W('CODE') +
      '</th><th class="tauxCol">' + W('TAUX') + '</th><th class="tempsCol">' + W('TEMPS') + '</th></tr></thead><tbody>' + rows + '</tbody></table></div>';
  }

  // -------------------------------------------------------------- bulletins --
  function renderBulletin(doc, ctx) {
    var n = child(doc, 'inc') || doc, d = ctx.dict;
    var w = new Writer(ctx, { periodFirst: true });
    function W(code) { return esc(d.word(code)); }
    var ver = child(n, 'version'), repl = child(n, 'remplace'), t = child(n, 'titre'), cons = child(n, 'cons');
    var titleHtml = t ? w.inline(t) : (cons && child(cons, 'libel') ? w.inline(child(cons, 'libel')) : '');
    var cond = cons && child(cons, 'cond') ? w.inline(child(cons, 'cond')) : '';
    var applStr = applOf(n) || '';
    var models = ctx.selection ? describeModels(applStr, ctx.selection, d) : applStr;
    var body = '';
    elements(n).filter(function (k) { return k.tag === 'diag' || k.tag === 'remede'; }).forEach(function (k) {
      var label = k.tag === 'diag' ? W('ORIGINE') : k.attrs.type === 'SERIE' ? W('SOLUTIONSERIE') : k.attrs.type === 'FUTUR' ? W('SOLUTIONFUTURE') : W('INTERAPV');
      body += '<div class="titreRubrique">' + esc(k.attrs.numeroOrdre || '') + '. ' + label + '</div>';
      var inner = elements(k).map(function (c) { return c.tag === 'modeop' ? w.blocks(elements(c)) : w.block(c); }).join('');
      body += k.tag === 'diag' ? inner : '<div class="remede">' + inner + '</div>';
    });
    return '<header class="sb-head"><div class="sb-ref">' + W('INFORAPID') + ' · ' + esc(ctx.ref) + (ver ? ' : ' + w.inline(ver) : '') +
      (repl ? ' · ' + w.inline(repl) : '') + '</div><h1 class="sb-title">' + titleHtml + '</h1>' +
      '<div class="sb-appl">' + W('POUR') + ' : ' + esc(models) + '</div>' +
      (cond ? '<div class="sb-cond"><b>' + W('CONDITTIONAPPARITION') + ' :</b> ' + cond + '</div>' : '') + '</header>' +
      '<div id="content" class="section_corps">' + body + '</div>';
  }

  // ----------------------------------------------------------------- public --

  function kindOf(doc) {
    if (child(doc, 'gam')) return 'gam';
    if (child(doc, 'inc')) return 'inc';
    if (child(doc, 'mpr')) return 'pr';
    if (child(doc, 'bdt')) return 'bdt';
  }

  function plainPhrases(n, dict) {
    return n.kids.map(function (k) {
      if (!isEl(k)) return k.trim() ? k : '';
      if (k.tag === 'phrase') return phrase(k, dict);
      if (k.tag === 'param') return '';
      return plainPhrases(k, dict);
    }).join('').replace(/\s+/g, ' ').trim();
  }

  function titleOf(tree, dict) {
    switch (kindOf(tree)) {
      case 'gam': case 'inc': {
        var t = child(child(tree, kindOf(tree)), 'titre');
        return t ? plainPhrases(t, dict) : '';
      }
      case 'pr': {
        var id = (child(child(tree, 'mpr'), 'sti') || { attrs: {} }).attrs.ident || '';
        return dict.get(D.PART_TITLE, id) || id;
      }
      case 'bdt': {
        var p = child(tree, 'bdt').attrs['cod-page'] || '';
        return dict.get(D.ORGAN2, p) || dict.get(D.ORGAN, p) || p;
      }
    }
    return '';
  }

  function makeCtx(json, opts) {
    return {
      dict: opts.dict instanceof Dict ? opts.dict : new Dict(opts.dict),
      ref: json.refDisplay || json.ref,
      selection: opts.selection || null,
      imageUrl: opts.imageUrl || function (p) { return p; }
    };
  }

  function render(json, opts) {
    opts = opts || {};
    var ctx = makeCtx(json, opts);
    var tree = json.tree ? toNode(json.tree) : null;
    var out = {
      title: (tree && titleOf(tree, ctx.dict)) || json.title || json.ref,
      nature: (json.natureCode && ctx.dict.get(D.PHRASE, json.natureCode)) ? capitalise(ctx.dict.get(D.PHRASE, json.natureCode)) : (json.nature || ''),
      applicability: json.appl && ctx.selection ? describeAppl(json.appl, ctx.selection, ctx.dict) : (json.applicability || ''),
      kind: tree ? kindOf(tree) : null,
      html: ''
    };
    if (!tree) return out;
    var kind = out.kind;
    out.html = '<article class="sb-doc sb-' + kind + '">' +
      (kind === 'gam' ? renderProcedure(tree, ctx) : kind === 'pr' ? renderParts(tree, ctx) : kind === 'bdt' ? renderTimes(tree, ctx) : kind === 'inc' ? renderBulletin(tree, ctx) : '') +
      '</article>';
    return out;
  }

  // Lightweight summary for document lists (no HTML).
  function summary(json, opts) {
    var r = render({ ref: json.ref, refDisplay: json.refDisplay, title: json.title, nature: json.nature, natureCode: json.natureCode,
      appl: json.appl, applicability: json.applicability }, opts);
    if (json.tree) r.title = titleOf(toNode(json.tree), makeCtx(json, opts || {}).dict) || r.title;
    return { ref: json.ref, refDisplay: json.refDisplay, title: r.title, nature: r.nature, applicability: r.applicability };
  }

  var api = { render: render, summary: summary, applies: applies, describeAppl: describeAppl, Dict: Dict, sections: D };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.SBRender = api;
})(typeof self !== 'undefined' ? self : this);
