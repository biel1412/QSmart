// Ambiente de teste do worker: D1 de mentira sobre node:sqlite (em memória), R2 de mentira e chaves de teste.
import { DatabaseSync } from "node:sqlite";
import { readFileSync, copyFileSync, mkdtempSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, dirname } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const aqui = dirname(fileURLToPath(import.meta.url));

export async function carregarWorker() {
  // o worker usa "export default": copia como .mjs para o Node importar como módulo
  const pasta = mkdtempSync(join(tmpdir(), "qsmart-worker-"));
  const destino = join(pasta, "worker.mjs");
  copyFileSync(join(aqui, "../../tools/proxy-portal/worker.js"), destino);
  return (await import(pathToFileURL(destino).href)).default;
}

export function novoAmbiente() {
  const db = new DatabaseSync(":memory:");
  db.exec(readFileSync(join(aqui, "esquema.sql"), "utf8"));
  const tam = () => 4096;
  class St {
    constructor(sql) { this.sql = sql; this.args = []; }
    bind(...a) { this.args = a.map(x => x === undefined ? null : x); return this; }
    async first() { const r = db.prepare(this.sql).get(...this.args); return r ? { ...r } : null; }
    async all() { const rs = db.prepare(this.sql).all(...this.args).map(r => ({ ...r })); return { results: rs, meta: { rows_read: rs.length, rows_written: 0, size_after: tam() } }; }
    async run() {
      if (/^\s*(SELECT|PRAGMA|WITH)/i.test(this.sql)) return this.all();
      const r = db.prepare(this.sql).run(...this.args);
      return { results: [], meta: { changes: Number(r.changes), last_row_id: Number(r.lastInsertRowid), rows_written: Number(r.changes), size_after: tam() } };
    }
  }
  const arquivos = new Map();
  const env = {
    DB: { prepare: s => new St(s), batch: async l => { const o = []; for (const s of l) o.push(await s.run()); return o; } },
    CHAVE_DADOS: "fAicjbbyghWzU6Ykyd21dO7L5gO4Kw0rjBybu9POiw8=", // chave só de teste
    CHAVE_GROQ: "gsk_teste", CHAVE_PORTAL: "", PACOTE_LIMPEZA_SEMPRE: "1",
    ARQUIVOS: {
      put: async (k, body) => { const b = Buffer.from(await new Response(body).arrayBuffer()); arquivos.set(k, b); return { size: b.length }; },
      get: async k => { const b = arquivos.get(k); return b ? { body: b, size: b.length } : null; },
      delete: async k => { arquivos.delete(k); },
      list: async () => ({ objects: [...arquivos].map(([key, b]) => ({ key, size: b.length, uploaded: new Date() })), truncated: false }),
    },
  };
  return { db, env, arquivos };
}

// Cliente simples: chama o worker como o navegador chamaria.
export function cliente(worker, env, ip = "10.0.0.1") {
  const chamar = async (metodo, caminho, { corpo, token, cabecalhos = {} } = {}) => {
    const h = { "Origin": "http://127.0.0.1:5199", "CF-Connecting-IP": ip, "User-Agent": "Mozilla/5.0 (Windows NT 10.0) Chrome/130", ...cabecalhos };
    if (corpo !== undefined) h["Content-Type"] = "application/json";
    if (token) h["Authorization"] = "Bearer " + token;
    const fila = [];
    const r = await worker.fetch(new Request("http://teste" + caminho, { method: metodo, headers: h, body: corpo === undefined ? undefined : JSON.stringify(corpo) }),
      env, { waitUntil: p => fila.push(Promise.resolve(p).catch(() => { })) });
    await Promise.all(fila);   // espera o que o servidor deixou rodando em segundo plano (limpezas)
    let dados = null; try { dados = await r.json(); } catch { }
    return { status: r.status, dados, headers: r.headers };
  };
  return {
    chamar,
    api: (m, rota, opc) => chamar(m, "/api/" + rota, opc),
    entrar: async (usuario, senha = "segredo123") => (await chamar("POST", "/api/entrar", { corpo: { usuario, senha } })).dados?.token,
  };
}
