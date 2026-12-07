// Full-text search over a model's ready-made index (data/search/en_GB/<ldp>.json, a MiniSearch v2
// export of title, applicability, nature and body text). BM25 ranking with exact, prefix and
// small-typo matches – a port of the Android app's SearchIndex.

const K = 1.2;
const B = 0.7;
const PREFIX_WEIGHT = 0.375;
const FUZZY_WEIGHT = 0.45;
const FIELD_BOOST = [2, 1, 1, 1]; // title counts double
const SPLIT = /[\n\r\p{Z}\p{P}]+/u;

export const tokens = (text) => String(text).toLowerCase().split(SPLIT).filter(Boolean);

export class SearchIndex {
  constructor(json) {
    const n = json.nextId;
    this.refs = new Array(n).fill(null);
    for (const [k, v] of Object.entries(json.documentIds)) this.refs[Number(k)] = v;
    this.titles = new Array(n).fill('');
    this.types = new Array(n).fill('');
    for (const [k, o] of Object.entries(json.storedFields || {})) {
      this.titles[Number(k)] = o.title || '';
      this.types[Number(k)] = o.typDoc || '';
    }
    this.fieldLen = new Array(n);
    for (const [k, a] of Object.entries(json.fieldLength)) this.fieldLen[Number(k)] = a;
    const al = json.averageFieldLength || [];
    this.avgLen = [0, 1, 2, 3].map((i) => Math.max(al[i] || 1, 1e-6));
    this.docCount = Math.max(json.documentCount || n, 1);
    const pairs = json.index.map(([term, fields]) => {
      const list = [];
      for (const [f, docs] of Object.entries(fields)) for (const [d, tf] of Object.entries(docs)) list.push(Number(f), Number(d), tf);
      return [term, list];
    });
    pairs.sort((a, b) => (a[0] < b[0] ? -1 : a[0] > b[0] ? 1 : 0));
    this.terms = pairs.map((p) => p[0]);
    this.postings = pairs.map((p) => p[1]);
  }

  lowerBound(word) {
    let lo = 0;
    let hi = this.terms.length;
    while (lo < hi) { const mid = (lo + hi) >>> 1; if (this.terms[mid] < word) lo = mid + 1; else hi = mid; }
    return lo;
  }

  /** Documents matching the query, best first. `allowed` (a Set of refs) limits the results. */
  search(query, allowed = null, limit = 200) {
    const q = tokens(query);
    if (!q.length) return [];
    const score = new Map();
    const matched = new Map(); // doc → how many query words it matched
    for (const word of q) {
      const perDoc = new Map();
      const add = (ti, weight) => {
        const p = this.postings[ti];
        const docs = new Set();
        for (let i = 0; i < p.length; i += 3) docs.add(p[i + 1]);
        const idf = Math.log(1 + (this.docCount - docs.size + 0.5) / (docs.size + 0.5));
        for (let i = 0; i < p.length; i += 3) {
          const f = p[i]; const d = p[i + 1]; const tf = p[i + 2];
          if (f >= 4) continue;
          const len = (this.fieldLen[d] && this.fieldLen[d][f]) ?? this.avgLen[f];
          const s = idf * (tf * (K + 1)) / (tf + K * (1 - B + B * len / this.avgLen[f])) * FIELD_BOOST[f] * weight;
          perDoc.set(d, (perDoc.get(d) || 0) + s);
        }
      };
      // exact + prefix matches
      for (let ti = this.lowerBound(word); ti < this.terms.length && this.terms[ti].startsWith(word); ti++) {
        const t = this.terms[ti];
        add(ti, t.length === word.length ? 1 : PREFIX_WEIGHT * word.length / t.length);
      }
      // small typos for longer words (about one wrong letter in five); short words stay exact,
      // or "glow" would also find "flow" and "blow"
      if (word.length >= 5) {
        const maxEd = Math.max(1, Math.floor(word.length * 0.2));
        for (let ti = 0; ti < this.terms.length; ti++) {
          const t = this.terms[ti];
          if (Math.abs(t.length - word.length) > maxEd || t.startsWith(word)) continue;
          const ed = editDistance(word, t, maxEd);
          if (ed >= 1 && ed <= maxEd) add(ti, FUZZY_WEIGHT * (1 - ed / (word.length + 1)));
        }
      }
      for (const [d, s] of perDoc) {
        score.set(d, (score.get(d) || 0) + s);
        matched.set(d, (matched.get(d) || 0) + 1);
      }
    }
    let candidates = [...score.keys()].filter((d) => this.refs[d] && (!allowed || allowed.has(this.refs[d])));
    // If some documents contain every word typed, show only those.
    if (q.length > 1 && candidates.some((d) => matched.get(d) === q.length)) candidates = candidates.filter((d) => matched.get(d) === q.length);
    const hits = candidates.map((d) => {
      const all = matched.get(d) || 0;
      return { ref: this.refs[d], title: this.titles[d] || this.refs[d], typDoc: this.types[d], score: score.get(d) * all * all / (q.length * q.length) };
    }).sort((a, b) => b.score - a.score);
    if (!hits.length) return [];
    // Drop weak matches: anything under a quarter of the best result.
    const top = hits[0].score;
    return hits.filter((x) => x.score >= top * 0.25).slice(0, limit);
  }
}

/** Levenshtein distance, giving up (returning max+1) once it exceeds `max`. */
function editDistance(a, b, max) {
  let prev = Array.from({ length: b.length + 1 }, (_, i) => i);
  let cur = new Array(b.length + 1);
  for (let i = 1; i <= a.length; i++) {
    cur[0] = i;
    let rowMin = i;
    for (let j = 1; j <= b.length; j++) {
      const cost = a[i - 1] === b[j - 1] ? 0 : 1;
      cur[j] = Math.min(cur[j - 1] + 1, prev[j] + 1, prev[j - 1] + cost);
      if (cur[j] < rowMin) rowMin = cur[j];
    }
    if (rowMin > max) return max + 1;
    [prev, cur] = [cur, prev];
  }
  return prev[b.length];
}
