// My garage: saved cars, kept in the user's app-data folder by the main process.

const host = window.sbHost;

class Store {
  constructor(name, fallback) {
    this.name = name;
    this.value = fallback;
    this.listeners = new Set();
  }
  async load() {
    const v = await host.store.get(this.name);
    if (v != null) this.value = v;
    return this;
  }
  async save(value) {
    this.value = value;
    await host.store.set(this.name, value);
    this.listeners.forEach((fn) => fn(value));
  }
  subscribe(fn) { this.listeners.add(fn); return () => this.listeners.delete(fn); }
}

/** Car: { vin, name, ldp, variantKey, variantLabel, year } */
export class Garage extends Store {
  constructor() { super('garage', []); }
  get cars() { return this.value; }
  byVin(vin) { return this.value.find((c) => c.vin === vin) || null; }
  /** Adds the car, or updates it if that VIN is already saved. */
  put(car) { return this.save([...this.value.filter((c) => c.vin !== car.vin), car]); }
  rename(vin, name) { return this.save(this.value.map((c) => (c.vin === vin ? { ...c, name } : c))); }
  remove(vin) { return this.save(this.value.filter((c) => c.vin !== vin)); }
}

/** Small per-user settings (last VIN typed, etc.). */
export class Settings extends Store {
  constructor() { super('settings', {}); }
  get(k, d = null) { return this.value[k] ?? d; }
  set(k, v) { return this.save({ ...this.value, [k]: v }); }
}

/**
 * Service history. Records use the same fields as the Android app, so backups move between them:
 * { id, vin, date: 'YYYY-MM-DD', mileage?, title, notes?, cost?, nextDate?, nextMileage?, doc?: { ldp, variantKey, ref, title } }
 */
export class ServiceLog extends Store {
  constructor() { super('services', []); }
  get records() { return this.value; }
  get(id) { return this.value.find((r) => r.id === id) || null; }
  /** Newest first. */
  forCar(vin) {
    return this.value.filter((r) => r.vin === vin)
      .sort((a, b) => (b.date < a.date ? -1 : b.date > a.date ? 1 : (b.mileage || 0) - (a.mileage || 0)));
  }
  put(r) { return this.save([...this.value.filter((x) => x.id !== r.id), r]); }
  remove(id) { return this.save(this.value.filter((x) => x.id !== id)); }
  /** When the next service is due, from the car's most recent job that set one. */
  due(vin) {
    const r = this.forCar(vin).find((x) => x.nextDate || x.nextMileage);
    if (!r) return null;
    const days = r.nextDate ? Math.round((Date.parse(`${r.nextDate}T00:00:00`) - Date.parse(`${today()}T00:00:00`)) / 86400000) : null;
    return { date: r.nextDate || null, mileage: r.nextMileage || null, from: r, days };
  }
  lastMileage(vin) {
    const m = this.value.filter((r) => r.vin === vin && r.mileage).map((r) => r.mileage);
    return m.length ? Math.max(...m) : null;
  }
}

/**
 * Bookmarks: starred documents and systems for one version of a model, with an optional note.
 * Same fields as the Android app, so backups move between them:
 * { id, ldp, variantKey, kind: 'doc' | 'system', ref, title, detail?, note?, created (ms) }
 */
export class Bookmarks extends Store {
  constructor() { super('bookmarks', []); }
  get all() { return this.value; }
  find(ldp, variantKey, kind, ref) {
    return this.value.find((b) => b.ldp === ldp && b.variantKey === variantKey && b.kind === kind && b.ref === ref) || null;
  }
  /** Newest first. */
  forVariant(ldp, variantKey) {
    return this.value.filter((b) => b.ldp === ldp && b.variantKey === variantKey).sort((a, b) => (b.created || 0) - (a.created || 0));
  }
  /** Adds or updates (one bookmark per document/system per version). */
  put(b) {
    const old = this.find(b.ldp, b.variantKey, b.kind, b.ref);
    const item = { ...b, id: old ? old.id : (b.id || crypto.randomUUID()), created: old ? old.created : (b.created || Date.now()) };
    if (!item.note) delete item.note;
    if (!item.detail) delete item.detail;
    return this.save([...this.value.filter((x) => x.id !== item.id), item]);
  }
  remove(id) { return this.save(this.value.filter((x) => x.id !== id)); }
}

export const today = () => {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
};

/** Backup file – the same format as the Android app's (app, format, cars, services, bookmarks). */
export const BACKUP = { APP: 'ServiceBook', FORMAT: 1 };
export function makeBackup(garage, services, version, bookmarks = null) {
  return {
    app: BACKUP.APP, format: BACKUP.FORMAT, appVersion: version, exported: new Date().toISOString(),
    cars: garage.cars, services: services.records, bookmarks: bookmarks ? bookmarks.all : [],
  };
}
/** Adds/updates cars (by VIN), jobs (by id) and bookmarks (by id, then by what they point at). Returns counts. */
export async function restoreBackup(json, garage, services, bookmarks = null) {
  if (!json || json.app !== BACKUP.APP) throw new Error('That isn’t a ServiceBook backup.');
  if ((json.format || 0) > BACKUP.FORMAT) throw new Error('This backup is from a newer ServiceBook. Update the app first.');
  const cars = (Array.isArray(json.cars) ? json.cars : []).filter((c) => c && c.vin);
  const jobs = (Array.isArray(json.services) ? json.services : []).filter((r) => r && r.vin && /^\d{4}-\d{2}-\d{2}$/.test(r.date || ''))
    .map((r) => ({ ...r, id: r.id || crypto.randomUUID() }));
  const knownCars = new Set(garage.cars.map((c) => c.vin));
  const knownJobs = new Set(services.records.map((r) => r.id));
  await garage.save([...garage.cars.filter((c) => !cars.some((x) => x.vin === c.vin)), ...cars]);
  await services.save([...services.records.filter((r) => !jobs.some((x) => x.id === r.id)), ...jobs]);
  // Older backups have no bookmarks; that's fine.
  let marks = [], newMarks = 0;
  if (bookmarks) {
    marks = (Array.isArray(json.bookmarks) ? json.bookmarks : []).filter((b) => b && b.ldp && b.ref)
      .map((b) => ({ ...b, kind: b.kind === 'system' ? 'system' : 'doc', variantKey: b.variantKey || '', title: b.title || b.ref }));
    let list = bookmarks.all;
    for (const b of marks) {
      const same = list.find((x) => x.id === b.id) || list.find((x) => x.ldp === b.ldp && x.variantKey === b.variantKey && x.kind === b.kind && x.ref === b.ref);
      if (!same) newMarks++;
      list = [...list.filter((x) => x !== same), { ...b, id: same ? same.id : (b.id || crypto.randomUUID()), created: b.created || Date.now() }];
    }
    await bookmarks.save(list);
  }
  return {
    cars: cars.length, newCars: cars.filter((c) => !knownCars.has(c.vin)).length, jobs: jobs.length,
    newJobs: jobs.filter((r) => !knownJobs.has(r.id)).length, bookmarks: marks.length, newBookmarks: newMarks,
  };
}
