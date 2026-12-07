// Data layer: model catalogue, dictionaries, versions, function trees and document titles.
// A port of the Android app's Catalog/Library/DocText (android/app/src/main/java/.../data).

const getJSON = async (url) => {
  const r = await fetch(url);
  if (r.status === 503) throw new Error('No internet connection, and this model isn’t downloaded.');
  if (!r.ok) throw new Error(`Not available (${r.status}).`);
  return r.json();
};

/** Variant keys look like "B0D=B0DAF&B0F=B0FBM"; files and routes use "B0D-B0DAF_B0F-B0FBM". */
export const Keys = {
  toFile: (key) => (key ? key.replace(/=/g, '-').replace(/&/g, '_') : 'default'),
  fromFile: (f) => (!f || f === 'default' ? '' : f.split('_').map((p) => p.replace('-', '=')).join('&')),
};

export const dataBase = (repo) => `sb://app/data/${repo}/data/`;

// ------------------------------------------------------------------ catalogue --
export class Catalog {
  static async load() {
    const [dict, manifest, vehicles] = await Promise.all([
      getJSON('shared/catalog/en_GB.json'), getJSON('shared/catalog/manifest.json'), getJSON('shared/catalog/vehicles.json'),
    ]);
    const names = dict['15'] || {};
    const ui = dict['38'] || {};
    const sets = manifest.report.datasets || {};
    const all = vehicles.map((o) => ({
      ldp: o.ldp,
      repo: o.repo,
      name: names[o.ldp] || o.label,
      group: ui[`accueil.lib${o.groupCode}`] || o.group,
      bytes: (sets[o.ldp] && sets[o.ldp].bytes) || 0,
      documents: (sets[o.ldp] && sets[o.ldp].documents) || 0,
    }));
    const c = new Catalog();
    c.models = [];
    const seen = new Set();
    for (const m of all) if (!seen.has(m.ldp)) { seen.add(m.ldp); c.models.push(m); }
    c.groups = [];
    for (const m of all) {
      let g = c.groups.find((x) => x.name === m.group);
      if (!g) c.groups.push((g = { name: m.group, models: [] }));
      g.models.push(m);
    }
    return c;
  }
  byLdp(ldp) { return this.models.find((m) => m.ldp === ldp) || null; }
}

// ----------------------------------------------------------------- dictionary --
export const DICT = { NATURE: 1, ORGAN: 2, PART_TITLE: 8, PHRASE: 9, ORGAN2: 12, SELECTOR: 16, FUNCTION: 37, UI: 38 };

export class Dict {
  constructor(json) { this.json = json; }
  get(section, code) {
    const s = this.json[String(section)];
    return s && Object.prototype.hasOwnProperty.call(s, code) ? s[code] : null;
  }
  lcdv(code) { return this.get(114, code) ?? this.get(14, code) ?? code; }
}

const cap = (s) => (s ? s.charAt(0).toUpperCase() + s.slice(1) : s);

/** The bits of the document format needed outside the renderer: titles for lists. */
const DocText = {
  tag: (n) => (Array.isArray(n) ? n[0] : null),
  attrs: (n) => (n && n[1] && typeof n[1] === 'object' && !Array.isArray(n[1]) ? n[1] : {}),
  kids: (n) => (Array.isArray(n && n[2]) ? n[2] : []),
  child(n, t) { return n ? this.kids(n).find((c) => this.tag(c) === t) || null : null; },
  text(n) { return typeof n === 'string' ? n : Array.isArray(n) ? this.kids(n).map((k) => this.text(k)).join('') : ''; },
  phrase(n, dict) {
    const code = this.attrs(n).code;
    const tpl = dict.get(DICT.PHRASE, code);
    if (tpl == null) return `[${code}]`;
    const params = this.kids(n).filter((c) => this.tag(c) === 'param').map((c) => this.text(c));
    return cap(tpl.replace(/'/g, '’').replace(/\*(\d+)/g, (_, i) => {
      const p = params[Number(i) - 1];
      return p == null || p === '/' ? '' : p;
    }));
  },
  plain(n, dict) {
    let out = '';
    for (const c of this.kids(n)) {
      if (typeof c === 'string') { if (c.trim()) out += c; }
      else if (Array.isArray(c)) {
        const t = this.tag(c);
        if (t === 'phrase') out += this.phrase(c, dict);
        else if (t !== 'param') out += this.plain(c, dict);
      }
    }
    return out.replace(/\s+/g, ' ').trim();
  },
  title(tree, dict) {
    for (const kind of ['gam', 'inc']) {
      const k = this.child(tree, kind);
      if (k) { const t = this.child(k, 'titre'); return t ? this.plain(t, dict) : ''; }
    }
    const m = this.child(tree, 'mpr');
    if (m) { const sti = this.child(m, 'sti'); const id = sti ? this.attrs(sti).ident || '' : ''; return dict.get(DICT.PART_TITLE, id) || id; }
    const b = this.child(tree, 'bdt');
    if (b) { const p = this.attrs(b)['cod-page'] || ''; return dict.get(DICT.ORGAN2, p) || dict.get(DICT.ORGAN, p) || p; }
    return '';
  },
};

// -------------------------------------------------------------------- library --
export class Library {
  constructor(catalog) {
    this.catalog = catalog;
    this.dicts = new Map();
    this.infos = new Map();
    this.summaryCache = new Map();
  }
  repoOf(ldp) {
    const m = this.catalog.byLdp(ldp);
    if (!m) throw new Error(`Unknown model ${ldp}`);
    return m.repo;
  }
  url(ldp, p) { return dataBase(this.repoOf(ldp)) + p; }

  dict(ldp) {
    if (!this.dicts.has(ldp)) {
      const p = getJSON(this.url(ldp, 'dict/en_GB.json')).then((j) => new Dict(j));
      p.catch(() => this.dicts.delete(ldp));
      this.dicts.set(ldp, p);
      if (this.dicts.size > 3) this.dicts.delete(this.dicts.keys().next().value);
    }
    return this.dicts.get(ldp);
  }

  typeLabel(dict, typDoc, fallback) {
    return dict.get(DICT.UI, `LIBTYPDOC${typDoc}`) || fallback || ({ 1: 'Parts', 2: 'Repair procedures', 6: 'Labour times' }[typDoc] || 'Documents');
  }

  variantLabel(sel, dict, fallback) {
    const vals = Object.values(sel || {});
    if (!vals.length) return fallback || 'All versions';
    return vals.map((v) => dict.lcdv(v)).join(' · ');
  }

  /** Selectors (engine, body, gearbox…) and the versions they make up. */
  async model(ldp) {
    if (this.infos.has(ldp)) return this.infos.get(ldp);
    const model = this.catalog.byLdp(ldp);
    if (!model) throw new Error(`Unknown model ${ldp}`);
    const [json, dict] = await Promise.all([getJSON(this.url(ldp, `vehicles/${ldp}.json`)), this.dict(ldp)]);
    const selectors = (json.selectors || []).map((s) => {
      const raw = dict.get(DICT.SELECTOR, s.id) || s.title || '';
      const up = raw.toUpperCase();
      const isEngine = up === 'ENGINE' || up === 'MOTEUR';
      const title = isEngine ? 'Engine' : up === 'SILHOUETTE' ? 'Body' : up.startsWith('BOITE') || up === 'GEARBOX' ? 'Gearbox' : cap(raw.toLowerCase());
      return {
        id: s.id, title, isEngine,
        values: (s.values || []).map((v) => ({ code: v.val, label: dict.get(114, v.val) ?? dict.get(14, v.val) ?? v.lib })),
      };
    });
    const variants = (json.variants || []).map((v) => ({
      key: v.key, selections: v.selections || {}, label: this.variantLabel(v.selections, dict, v.label),
    }));
    const info = { model, selectors, variants, engineSelector: selectors.find((s) => s.isEngine) || null };
    this.infos.set(ldp, info);
    return info;
  }

  /** A version's function tree (Mechanical › Engine › Timing…) and the documents under each leaf. */
  async variant(ldp, key) {
    const [json, dict] = await Promise.all([getJSON(this.url(ldp, `variants/${ldp}/${Keys.toFile(key)}.json`)), this.dict(ldp)]);
    const domain = (o) => ({
      id: o.id,
      label: (o.phrase && cap(dict.get(DICT.FUNCTION, o.phrase))) || o.label,
      children: (o.children || []).map(domain),
    });
    const leaves = {};
    for (const [id, leaf] of Object.entries(json.leaves || {})) {
      leaves[id] = (leaf.types || []).map((t) => ({ typDoc: t.typDoc, label: this.typeLabel(dict, t.typDoc, t.label), refs: t.refs || [] }));
    }
    return {
      label: this.variantLabel(json.variant && json.variant.selections, dict, json.variant && json.variant.label),
      domains: (json.domains || []).map(domain),
      leaves,
    };
  }

  /** Titles for a list of documents (fetched 8 at a time, cached). */
  async summaries(ldp, refs) {
    const dict = await this.dict(ldp);
    const out = new Array(refs.length);
    let next = 0;
    const work = async () => {
      while (next < refs.length) {
        const i = next++;
        const ref = refs[i];
        const ck = `${ldp}/${ref}`;
        if (this.summaryCache.has(ck)) { out[i] = this.summaryCache.get(ck); continue; }
        try {
          const j = await getJSON(this.url(ldp, `docs/${ref}.json`));
          const nat = j.natureCode;
          const s = {
            ref,
            refDisplay: j.refDisplay || ref,
            title: (j.tree && DocText.title(j.tree, dict)) || j.title || ref,
            nature: (nat && cap(dict.get(DICT.PHRASE, nat) || '')) || j.nature || '',
          };
          this.summaryCache.set(ck, s);
          out[i] = s;
        } catch (e) {
          out[i] = { ref, refDisplay: ref, title: ref, nature: 'Not available offline' };
        }
      }
    };
    await Promise.all(Array.from({ length: Math.min(8, refs.length) }, work));
    return out;
  }
}

// ------------------------------------------------------------------------ VIN --
/** Offline Citroën VIN decoding with the shared rules (shared/vin/rules.json). */
export class VinDecoder {
  static async load() {
    const j = await getJSON('shared/vin/rules.json');
    const d = new VinDecoder();
    d.makes = j.makes;
    d.rules = j.models.map((o) => ({ re: new RegExp(o.re), models: o.models, split: o.split ?? null }));
    d.engines = j.engines || {};
    d.bodyHints = j.bodyHints || {};
    return d;
  }
  clean(raw) { return String(raw || '').toUpperCase().replace(/[^A-Z0-9]/g, ''); }
  year(c) {
    if (c >= '1' && c <= '9') return 2000 + Number(c);
    const i = 'ABCDEFGHJKLMNPRSTVWXY'.indexOf(c);
    if (i < 0) return null;
    const max = new Date().getFullYear() + 1;
    return [2010 + i, 1980 + i].find((y) => y <= max) ?? null;
  }
  decode(raw) {
    const vin = this.clean(raw);
    if (vin.length !== 17) return { vin, error: `A VIN is 17 characters – this one has ${vin.length}.` };
    if (/[IOQ]/.test(vin)) return { vin, error: 'VINs never contain I, O or Q – check for 1 and 0.' };
    const wmi = vin.slice(0, 3);
    if (!this.makes.includes(wmi)) return { vin, error: `This doesn’t look like a Citroën VIN (they start with ${this.makes.join(' or ')}; this starts with ${wmi}).` };
    const vds = vin.slice(3, 9);
    const rule = this.rules.find((r) => r.re.test(vds));
    const year = this.year(vin[9]);
    let models = rule ? rule.models : [];
    if (rule && rule.split != null && year != null && models.length === 2) models = [year <= rule.split ? models[0] : models[1]];
    const engineCode = vds.slice(2, 5);
    return { vin, error: null, year, models, modelCode: vds.slice(0, 2), engineCode, engineTokens: this.engines[engineCode] || [] };
  }
  /** Which engine values in a model's list match this VIN's engine code. */
  matchEngines(tokens, values) {
    const norm = (s) => String(s).toUpperCase().replace(/\s+/g, ' ');
    for (const t of tokens) {
      const hits = values.filter((v) => norm(v.label).includes(norm(t))).map((v) => v.code);
      if (hits.length) return hits;
    }
    return [];
  }
}
