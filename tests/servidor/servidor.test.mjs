// Testes automáticos do servidor do QSmart (worker). Rodam com: node --test tests/servidor
import { test, before } from "node:test";
import assert from "node:assert/strict";
import { carregarWorker, novoAmbiente, cliente } from "./banco.mjs";

let worker;
before(async () => { worker = await carregarWorker(); });

// cria contas; a primeira vira administradora, as outras são aprovadas por ela
async function preparar(nomes = ["ana.admin", "bia.lider", "caio.lider", "duda.lider"]) {
  const { db, env, arquivos } = novoAmbiente();
  const c = cliente(worker, env);
  for (const u of nomes) {
    const [n, s] = u.split(".");
    await c.api("POST", "cadastro", { corpo: { usuario: u, nome: n, sobrenome: s, senha: "segredo123" } });
  }
  const adm = await c.entrar(nomes[0]);
  const lista = (await c.api("GET", "admin/usuarios", { token: adm })).dados;
  const ids = Object.fromEntries((lista.usuarios || lista).map(x => [x.usuario, x.id]));
  for (const u of nomes.slice(1)) await c.api("POST", "admin/usuario", { corpo: { id: ids[u], status: "ativo", papel: "lideranca" }, token: adm });
  return { db, env, c, adm, ids, arquivos };
}

test("Portal da Transparência e IA: sem sessão do QSmart, o servidor recusa (401)", async () => {
  const { c } = await preparar(["ana.admin"]);
  const portal = await c.chamar("GET", "/api-de-dados/servidores?pagina=1");
  assert.equal(portal.status, 401);
  const ia = await c.chamar("POST", "/groq/openai/v1/chat/completions", { corpo: { model: "x", messages: [] } });
  assert.equal(ia.status, 401);
  const falsa = await c.chamar("GET", "/api-de-dados/servidores", { cabecalhos: { "X-QSmart-Sessao": "token-inventado" } });
  assert.equal(falsa.status, 401);
});

test("Senha errada 5 vezes: a conta trava, mesmo com a senha certa depois", async () => {
  const { c } = await preparar(["ana.admin", "bia.lider"]);
  for (let i = 0; i < 5; i++) assert.equal((await c.api("POST", "entrar", { corpo: { usuario: "bia.lider", senha: "errada" } })).status, 401);
  const certa = await c.api("POST", "entrar", { corpo: { usuario: "bia.lider", senha: "segredo123" } });
  assert.equal(certa.status, 429);
  assert.equal(certa.dados.token, undefined);
});

test("Login: a mensagem não revela se o usuário existe", async () => {
  const { c } = await preparar(["ana.admin"]);
  const naoExiste = await c.api("POST", "entrar", { corpo: { usuario: "ninguem.aqui", senha: "x" } });
  const senhaErrada = await c.api("POST", "entrar", { corpo: { usuario: "ana.admin", senha: "x" } });
  assert.equal(naoExiste.status, 401);
  assert.equal(naoExiste.dados.erro, senhaErrada.dados.erro);
});

test("Muitas tentativas erradas da mesma rede: bloqueia a rede, outra rede segue normal", async () => {
  const { env } = await preparar(["ana.admin"]);
  const rede = cliente(worker, env, "203.0.113.9");
  let ultimo;
  for (let i = 0; i < 31; i++) ultimo = await rede.api("POST", "entrar", { corpo: { usuario: `teste${i}.x`, senha: "x" } });
  assert.equal(ultimo.status, 429);
  const outra = cliente(worker, env, "198.51.100.7");
  assert.ok(await outra.entrar("ana.admin"), "outra rede deveria conseguir entrar");
});

test("Tela bloqueada: tudo devolve 423 até digitar a senha", async () => {
  const { c } = await preparar(["ana.admin"]);
  const t = await c.entrar("ana.admin");
  assert.equal((await c.api("POST", "conta/travar", { token: t, corpo: {} })).status, 200);
  assert.equal((await c.api("GET", "chat/resumo", { token: t })).status, 423);
  // proxies também ficam fechados com a tela bloqueada
  assert.equal((await c.chamar("GET", "/api-de-dados/x", { cabecalhos: { "X-QSmart-Sessao": t } })).status, 401);
  assert.equal((await c.api("POST", "conta/destravar", { token: t, corpo: { senha: "errada" } })).status, 401);
  assert.equal((await c.api("POST", "conta/destravar", { token: t, corpo: { senha: "segredo123" } })).status, 200);
  assert.equal((await c.api("GET", "chat/resumo", { token: t })).status, 200);
});

test("Grupos temporários: só quem está no grupo vê e escreve", async () => {
  const { c, ids } = await preparar();
  const [bia, caio, duda] = [await c.entrar("bia.lider"), await c.entrar("caio.lider"), await c.entrar("duda.lider")];
  const g = await c.api("POST", "chat/grupo", { token: bia, corpo: { nome: "Plantão", dias: 2, membros: [ids["caio.lider"]] } });
  assert.equal(g.status, 200);
  const gid = g.dados.id;
  assert.equal((await c.api("POST", "chat/grupo/msg", { token: caio, corpo: { id: gid, texto: "oi, time" } })).status, 200);
  // a Duda não foi convidada: não vê o grupo na lista, não lê e não escreve
  const listaDuda = (await c.api("GET", "chat/resumo", { token: duda })).dados;
  assert.equal(listaDuda.grupos.length, 0);
  assert.equal((await c.api("GET", `chat/grupo?id=${gid}`, { token: duda })).status, 404);
  assert.equal((await c.api("POST", "chat/grupo/msg", { token: duda, corpo: { id: gid, texto: "entrei?" } })).status, 404);
  // quem está vê a mensagem
  const visto = (await c.api("GET", `chat/grupo?id=${gid}`, { token: bia })).dados;
  assert.ok(visto.msgs.some(m => m.texto === "oi, time"));
});

test("Grupos: duram no máximo 5 dias", async () => {
  const { c, ids } = await preparar();
  const bia = await c.entrar("bia.lider");
  const r = await c.api("POST", "chat/grupo", { token: bia, corpo: { nome: "Longo", dias: 6, membros: [ids["caio.lider"]] } });
  assert.equal(r.status, 400);
});

test("Mensagens ficam cifradas no banco (LGPD)", async () => {
  const { c, db, ids } = await preparar();
  const bia = await c.entrar("bia.lider");
  const g = await c.api("POST", "chat/grupo", { token: bia, corpo: { nome: "Sigilo", dias: 1, membros: [ids["caio.lider"]] } });
  await c.api("POST", "chat/grupo/msg", { token: bia, corpo: { id: g.dados.id, texto: "CPF 123.456.789-00" } });
  const bruto = db.prepare("SELECT texto FROM chat_grupo_msgs").all().map(x => x.texto).join(" ");
  assert.ok(!bruto.includes("123.456"), "o texto não pode aparecer aberto no banco");
  const nomes = db.prepare("SELECT nome FROM chat_grupos").all().map(x => x.nome).join(" ");
  assert.ok(!nomes.includes("Sigilo"));
});

test("Auditoria: só o administrador abre, e o login fica registrado", async () => {
  const { c, adm } = await preparar(["ana.admin", "bia.lider"]);
  const bia = await c.entrar("bia.lider");
  assert.equal((await c.api("GET", "admin/auditoria", { token: bia })).status, 403);
  const r = await c.api("GET", "admin/auditoria", { token: adm });
  assert.equal(r.status, 200);
  assert.ok(JSON.stringify(r.dados).includes("login"), "o registro deveria ter entradas de login");
});

test("Respostas da API não ficam em cache e têm cabeçalhos de proteção", async () => {
  const { c } = await preparar(["ana.admin"]);
  const t = await c.entrar("ana.admin");
  const r = await c.api("GET", "chat/resumo", { token: t });
  assert.equal(r.headers.get("Cache-Control"), "no-store");
  assert.equal(r.headers.get("X-Content-Type-Options"), "nosniff");
});

test("Site de fora (outra origem) não recebe liberação de CORS", async () => {
  const { env } = await preparar(["ana.admin"]);
  const r = await worker.fetch(new Request("http://teste/api/entrar", { method: "OPTIONS", headers: { Origin: "https://site-malicioso.com" } }), env, { waitUntil() { } });
  assert.notEqual(r.headers.get("Access-Control-Allow-Origin"), "https://site-malicioso.com");
});

test("Smart Talent: cada pessoa só vê os próprios painéis, e tudo fica cifrado", async () => {
  const { c, db } = await preparar(["ana.admin", "bia.lider", "caio.lider"]);
  const [bia, caio] = [await c.entrar("bia.lider"), await c.entrar("caio.lider")];
  const doc = JSON.stringify([{ Nome: "Maria Souza", Volume: 3410 }]);
  assert.equal((await c.api("POST", "talent", { token: bia, corpo: { chave: "insimatch.colaboradores", dados: doc } })).status, 200);
  const minha = (await c.api("GET", "talent", { token: bia })).dados.docs;
  assert.equal(minha["insimatch.colaboradores"], doc);
  const dele = (await c.api("GET", "talent", { token: caio })).dados.docs;
  assert.deepEqual(dele, {});
  const bruto = db.prepare("SELECT dados FROM talent").all().map(x => x.dados).join(" ");
  assert.ok(!bruto.includes("Maria"), "o conteúdo não pode aparecer aberto no banco");
});

test("Smart Talent: imagens só voltam para o dono, e chaves estranhas são recusadas", async () => {
  const { c } = await preparar(["ana.admin", "bia.lider", "caio.lider"]);
  const [bia, caio] = [await c.entrar("bia.lider"), await c.entrar("caio.lider")];
  const img = "data:image/png;base64,iVBORw0KGgo=";
  assert.equal((await c.api("POST", "talent/img", { token: bia, corpo: { id: "abc123", dados: img } })).status, 200);
  assert.equal((await c.api("GET", "talent/img?ids=abc123", { token: bia })).dados.imgs.abc123, img);
  assert.deepEqual((await c.api("GET", "talent/img?ids=abc123", { token: caio })).dados.imgs, {});
  assert.equal((await c.api("POST", "talent/img", { token: bia, corpo: { id: "x", dados: "javascript:alert(1)" } })).status, 400);
  assert.equal((await c.api("POST", "talent", { token: bia, corpo: { chave: "../../etc", dados: "{}" } })).status, 400);
  assert.equal((await c.api("POST", "talent", { token: bia, corpo: { chave: "img:roubada", dados: "{}" } })).status, 400);
  // a lista de documentos não traz as imagens
  assert.equal(Object.keys((await c.api("GET", "talent", { token: bia })).dados.docs).length, 0);
  // a cópia completa traz as imagens, só do dono
  assert.equal((await c.api("GET", "talent/tudo", { token: bia })).dados.imgs.abc123, img);
  assert.deepEqual((await c.api("GET", "talent/tudo", { token: caio })).dados.imgs, {});
  // apagar
  assert.equal((await c.api("DELETE", "talent/img?id=abc123", { token: bia })).status, 200);
  assert.deepEqual((await c.api("GET", "talent/img?ids=abc123", { token: bia })).dados.imgs, {});
});

test("Smart Talent: item grande demais é recusado sem gravar", async () => {
  const { c } = await preparar(["ana.admin", "bia.lider"]);
  const bia = await c.entrar("bia.lider");
  const r = await c.api("POST", "talent", { token: bia, corpo: { chave: "grande", dados: "x".repeat(1_300_000) } });
  assert.equal(r.status, 413);
  assert.equal((await c.api("GET", "talent", { token: bia })).dados.docs.grande, undefined);
});

test("Pacote Smart: arquivo salvo na conta, cifrado, e só o dono abre", async () => {
  const { c, arquivos } = await preparar(["ana.admin", "bia.lider", "caio.lider"]);
  const [bia, caio] = [await c.entrar("bia.lider"), await c.entrar("caio.lider")];
  const conteudo = JSON.stringify({ cel: [["Orçamento sigiloso"]] });
  const s = await c.api("POST", "pk/arquivo", { token: bia, corpo: { app: "math", nome: "Orçamento 2027", conteudo } });
  assert.equal(s.status, 200);
  const id = s.dados.id;
  assert.ok(s.dados.expiraEm > new Date(Date.now() + 29 * 864e5).toISOString(), "expira em 30 dias");
  const lista = (await c.api("GET", "pk/arquivos?app=math", { token: bia })).dados.arquivos;
  assert.equal(lista.length, 1); assert.equal(lista[0].nome, "Orçamento 2027");
  assert.equal((await c.api("GET", `pk/arquivo?id=${id}`, { token: bia })).dados.conteudo, conteudo);
  // outra pessoa não vê, não abre e não sobrescreve
  assert.equal((await c.api("GET", "pk/arquivos?app=math", { token: caio })).dados.arquivos.length, 0);
  assert.equal((await c.api("GET", `pk/arquivo?id=${id}`, { token: caio })).status, 404);
  assert.equal((await c.api("POST", "pk/arquivo", { token: caio, corpo: { id, app: "math", nome: "x", conteudo: "{}" } })).status, 404);
  // no armazenamento, só texto cifrado
  const bruto = [...arquivos.values()].map(b => b.toString()).join(" ");
  assert.ok(!bruto.includes("sigiloso"), "o conteúdo não pode aparecer aberto");
  // apagar
  assert.equal((await c.api("DELETE", `pk/arquivo?id=${id}`, { token: bia })).status, 200);
  assert.equal((await c.api("GET", "pk/arquivos?app=math", { token: bia })).dados.arquivos.length, 0);
});

test("Pacote Smart: avisa 3 dias antes e apaga 30 dias depois da última edição", async () => {
  const { c, db } = await preparar(["ana.admin", "bia.lider"]);
  const bia = await c.entrar("bia.lider");
  const dia = n => new Date(Date.now() - n * 864e5).toISOString();
  const a = (await c.api("POST", "pk/arquivo", { token: bia, corpo: { app: "screen", nome: "Reunião antiga", conteudo: "{}" } })).dados.id;
  const b = (await c.api("POST", "pk/arquivo", { token: bia, corpo: { app: "write", nome: "Quase vencendo", conteudo: "{}" } })).dados.id;
  const n = (await c.api("POST", "pk/arquivo", { token: bia, corpo: { app: "write", nome: "Novo", conteudo: "{}" } })).dados.id;
  await c.api("POST", "talent", { token: bia, corpo: { chave: "insimatch.colaboradores", dados: "[]" } });
  db.prepare("UPDATE pk_arquivos SET atualizado_em = ? WHERE id = ?").run(dia(31), a);
  db.prepare("UPDATE pk_arquivos SET atualizado_em = ? WHERE id = ?").run(dia(28), b);
  db.prepare("UPDATE talent SET atualizado_em = ?").run(dia(28));
  await c.api("GET", "pk/arquivos?app=write", { token: bia });   // dispara a limpeza
  const ids = db.prepare("SELECT id FROM pk_arquivos").all().map(x => x.id);
  assert.ok(!ids.includes(a), "o de 31 dias foi apagado");
  assert.ok(ids.includes(b) && ids.includes(n), "os outros ficam");
  const notif = (await c.api("GET", "notif", { token: bia })).dados.itens.filter(x => x.tipo === "expira");
  assert.deepEqual(notif.map(x => x.nome).sort(), ["Quase vencendo", "Seus painéis do Smart Talent"]);
  assert.ok(notif.find(x => x.nome === "Quase vencendo").ref.startsWith("smart-write?arquivo="));
  // não repete o aviso
  await c.api("GET", "pk/arquivos?app=write", { token: bia });
  assert.equal((await c.api("GET", "notif", { token: bia })).dados.itens.filter(x => x.tipo === "expira").length, 2);
  // editar de novo volta o prazo para 30 dias
  await c.api("POST", "pk/arquivo", { token: bia, corpo: { id: b, app: "write", nome: "Quase vencendo", conteudo: "{\"v\":2}" } });
  assert.equal(db.prepare("SELECT avisado FROM pk_arquivos WHERE id = ?").get(b).avisado, 0);
  // Smart Talent parado há 31 dias some inteiro
  db.prepare("UPDATE talent SET atualizado_em = ?").run(dia(31));
  await c.api("GET", "talent/prazo", { token: bia });
  assert.equal(db.prepare("SELECT COUNT(*) AS n FROM talent").get().n, 0);
});

test("Papel Inspetor: o administrador consegue dar, e papel inventado é ignorado", async () => {
  const { c, adm, ids, db } = await preparar(["ana.admin", "bia.lider"]);
  assert.equal((await c.api("POST", "admin/usuario", { token: adm, corpo: { id: ids["bia.lider"], papel: "inspetor" } })).status, 200);
  assert.equal(db.prepare("SELECT papel FROM usuarios WHERE usuario = 'bia.lider'").get().papel, "inspetor");
  await c.api("POST", "admin/usuario", { token: adm, corpo: { id: ids["bia.lider"], papel: "dono-do-mundo" } });
  assert.equal(db.prepare("SELECT papel FROM usuarios WHERE usuario = 'bia.lider'").get().papel, "inspetor");
});
