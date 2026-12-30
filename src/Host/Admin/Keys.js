"use strict";
const $ = id => document.getElementById(id);
const scopes = {
  "tutoring:read":"答疑记录（全部学科）", "tutoring:images":"答疑原图（需答疑记录权限）",
  "students:read":"学生基本信息", "reports:read":"读取报告", "reports:materials":"读取附件",
  "reports:private":"私密证据", "reports:write":"写入报告", "listening:read":"听课记录"
};
const selected = new Map(), subjects = new Map();
let csrf, page = 1;
function element(tag, text, cls = "") {
  const node = document.createElement(tag);
  node.textContent = text;
  node.className = cls;
  return node;
}
function button(text, action) {
  const node = element("button", text);
  node.type = "button";
  node.onclick = action;
  return node;
}
function check(group, name, value, label) {
  const box = element("input", "");
  box.type = "checkbox";
  box.name = name;
  box.value = value;
  const wrapper = element("label", " " + label);
  wrapper.prepend(box);
  $(group).append(wrapper);
}
function api(path, method, body) {
  return adminRequest("/admin/keys" + path, method, body);
}
async function adminRequest(path, method = "GET", body) {
  const headers = method === "GET" ? {} : {"X-Studia-CSRF":csrf, "Content-Type":"application/json"};
  const response = await fetch(path, {method, headers, body: JSON.stringify(body), cache:"no-store"});
  if (!response.ok) throw Error(response.status === 401 ? "登录已过期，请刷新页面。" :
    response.status === 409 && path.startsWith("/admin/students/") ? "会话正在答疑，请在结束后重试。" :
    response.status === 404 ? "记录不存在，请刷新后重试。" :
    response.status === 400 ? "请核对输入内容或刷新后重试。" : "请求失败，请稍后重试。");
  return response.status === 204 ? null : response.json();
}
function date(value) { return new Date(value).toLocaleString("zh-CN", {hour12:false}); }
function render(key, names) {
  const card = element("section", ""), row = element("div", "", "row");
  const status = key.revokedAt ? "已撤销" : key.expiresAt && Date.parse(key.expiresAt) <= Date.now() ?
    "已过期" : !key.students.length ? "无授权学生" : "有效";
  row.append(element("h2", key.name), element("span", status, status === "有效" ? "badge" : "badge off"),
    element("span", key.protocols.join(" / ").toUpperCase(), "muted"), element("div", "", "spacer"));
  if (!key.revokedAt) {
    const revoke = button("撤销", async () => {
      if (!confirm("撤销 " + key.name + " 的密钥 " + key.id + "？此操作无法恢复。")) return;
      try { await api("/" + key.id, "DELETE"); await load(page); }
      catch (e) { $("error").textContent = e.message; }
    });
    revoke.className = "danger";
    row.append(revoke);
  }
  const list = element("dl", "");
  const line = (name, value) => list.append(element("dt", name), element("dd", value));
  line("学生", key.students.map(id => (names[id] || "已移除") + " · " + id.slice(0,8)).join("、") || "无");
  line("学科", key.subjects.map(id => subjects.get(id)).join("、"));
  line("权限", key.permissions.map(p => scopes[p]).join("、"));
  line("有效期", date(key.createdAt) + " 至 " + (key.expiresAt ? date(key.expiresAt) : "长期有效"));
  line("最近使用", key.lastUsedAt ? date(key.lastUsedAt) : "尚未使用");
  if (key.revokedAt) line("撤销时间", date(key.revokedAt));
  card.append(row, list, element("small", "ID  " + key.id));
  return card;
}
async function load(n) {
  try {
    const data = await api("?page=" + n);
    $("error").textContent = "";
    page = n;
    $("keys").replaceChildren(...data.items.map(k => render(k, data.names)));
    if (!data.items.length) $("keys").append(element("section", "尚未创建密钥。创建后可在这里查看授权范围和使用时间。"));
    $("prev").disabled = page === 1;
    $("next").disabled = !data.hasMore;
    $("page").textContent = "第 " + page + " 页";
  } catch (e) { $("error").textContent = e.message; }
}
function selection() {
  $("selected").replaceChildren(...[...selected].map(([id, title]) =>
    button(title + " ×", () => { selected.delete(id); selection(); })));
}
async function search(n) {
  const q = $("query").value.trim();
  if (!q) return;
  try {
    const data = await api("/students?q=" + encodeURIComponent(q) + "&page=" + n);
    $("results").replaceChildren();
    for (const student of data.items) {
      const title = student.name + " · 年级 " + student.grade + " · " + student.id.slice(0,8);
      $("results").append(button(title, () => { selected.set(student.id, title); selection(); }));
    }
    if (!data.items.length) $("results").textContent = "未找到匹配的学生";
    if (n > 1) $("results").append(button("上一页", () => search(n-1)));
    if (data.hasMore) $("results").append(button("下一页", () => search(n+1)));
  } catch (e) { $("formError").textContent = e.message; }
}
$("query").onkeydown = e => { if (e.key === "Enter") { e.preventDefault(); search(1); } };
$("search").onclick = () => search(1);
$("prev").onclick = () => load(page-1);
$("next").onclick = () => load(page+1);
$("new").onclick = () => {
  $("issue").reset(); selected.clear(); selection();
  $("results").replaceChildren(); $("formError").textContent = ""; $("editor").showModal();
};
$("cancel").onclick = () => $("editor").close();
$("issue").onsubmit = async e => {
  e.preventDefault();
  const form = new FormData(e.target);
  const data = {name:$("caller").value.trim(), students:[...selected.keys()], protocols:form.getAll("protocol"),
    subjects:form.getAll("subject").map(Number), permissions:form.getAll("permission"),
    expiresAt:$("expiry").value ? new Date($("expiry").value).toISOString() : null};
  if (!data.name || !data.students.length || !data.protocols.length || !data.subjects.length || !data.permissions.length) {
    $("formError").textContent = "请填写名称并选择协议、学生、学科及权限。"; return;
  }
  if (data.permissions.some(p => ["reports:private","reports:materials"].includes(p)) && !data.permissions.includes("reports:read")) {
    $("formError").textContent = "私密证据和附件权限需要同时勾选读取报告。"; return;
  }
  if (data.permissions.includes("tutoring:images") && !data.permissions.includes("tutoring:read")) {
    $("formError").textContent = "答疑原图权限需要同时勾选答疑记录。"; return;
  }
  $("save").disabled = true;
  try {
    const issued = await api("", "POST", data);
    $("editor").close(); $("secret").value = issued.key; $("created").showModal(); await load(1);
  } catch (e) { $("formError").textContent = e.message; }
  finally { $("save").disabled = false; }
};
$("copy").onclick = async () => {
  $("secret").select();
  try { await navigator.clipboard.writeText($("secret").value); $("copy").textContent = "已复制"; }
  catch { $("copy").textContent = "请手动复制所选密钥"; }
};
function clearSecret() {
  $("secret").value = "";
  $("copy").textContent = "复制密钥";
}
$("close").onclick = () => { clearSecret(); $("created").close(); };
$("created").onclose = clearSecret;
window.addEventListener("pagehide", clearSecret);
$("logout").onclick = () => {
  if (!csrf) return;
  $("logout").disabled = true;
  clearSecret();
  const form = document.createElement("form");
  form.method = "POST";
  form.action = "/admin/keys/logout";
  const proof = document.createElement("input");
  proof.type = "hidden";
  proof.name = "__RequestVerificationToken";
  proof.value = csrf;
  form.append(proof);
  document.body.append(form);
  form.submit();
};
async function init() {
  $("endpoint").textContent = location.origin + "/mcp";
  try {
    const session = await api("/session");
    csrf = session.token;
    $("account").textContent = session.name;
    for (const s of session.subjects) { subjects.set(s.id,s.name); check("subjects","subject",s.id,s.name); }
    for (const [p,title] of Object.entries(scopes)) check("permissions","permission",p,title);
    $("chatTab").disabled = $("new").disabled = false;
    await load(1);
  } catch (e) { $("keys").textContent = e.message; }
}

function showPanel(chat) {
  $("keyPanel").hidden = chat;
  $("tutoring").hidden = !chat;
  $("keyTab").setAttribute("aria-pressed", String(!chat));
  $("chatTab").setAttribute("aria-pressed", String(chat));
  $("error").textContent = "";
  if (chat) $("studentQuery").focus();
}
$("keyTab").onclick = () => showPanel(false);
$("chatTab").onclick = () => showPanel(true);

function tutoringPanel() {
  let student, searchVersion = 0, listVersion = 0;
  const root = () => "/admin/students/" + student.id + "/tutoring/conversations";
  const deleted = () => $("visibility").value === "deleted";
  const studentLabel = s => s.name + " · 年级 " + s.grade + " · " + s.id.slice(0,8);
  const pages = (n, more, go) => [
    ...(n > 1 ? [button("上一页", () => go(n-1))] : []),
    element("span", "第 " + n + " 页"),
    ...(more ? [button("下一页", () => go(n+1))] : [])
  ];
  function resetStudent() {
    searchVersion++;
    listVersion++;
    student = null;
    $("catalog").hidden = true;
    $("matches").replaceChildren();
    $("chats").replaceChildren();
    $("notice").textContent = "";
  }
  async function find(q, n) {
    resetStudent();
    if (!q) return;
    const version = searchVersion;
    $("matches").textContent = "正在搜索…";
    try {
      const data = await api("/students?q=" + encodeURIComponent(q) + "&page=" + n);
      if (version !== searchVersion) return;
      $("matches").replaceChildren();
      for (const s of data.items) {
        const choice = button(studentLabel(s), () => {
          for (const el of $("matches").querySelectorAll("[aria-pressed]"))
            el.setAttribute("aria-pressed", String(el === choice));
          student = s;
          $("learner").textContent = studentLabel(s);
          $("visibility").value = "active";
          $("catalog").hidden = false;
          loadChats(1);
        });
        choice.setAttribute("aria-pressed", "false");
        $("matches").append(choice);
      }
      if (!data.items.length) $("matches").textContent = "未找到匹配的学生";
      if (n > 1 || data.hasMore) $("matches").append(...pages(n, data.hasMore, p => find(q, p)));
    } catch (e) { if (version === searchVersion) $("matches").textContent = e.message; }
  }
  function card(item, n) {
    const node = element("section", ""), row = element("div", "", "row");
    const action = button(item.deletedAt ? "恢复" : "软删除", () => confirmChange(item, n));
    action.className = item.deletedAt ? "primary" : "danger";
    row.append(element("h2", item.title || "未命名会话", "spacer"), action);
    node.append(row, element("small", "更新于 " + date(item.updatedAt) + " · " + item.id));
    if (item.deletedAt) {
      node.append(element("div", "删除于 " + date(item.deletedAt) + " · 操作人 " + item.deletedBy, "muted"));
      if (item.deleteReason) node.append(element("div", "删除原因：" + item.deleteReason));
    }
    return node;
  }
  async function loadChats(n, message = "") {
    const version = ++listVersion;
    $("notice").textContent = message;
    $("chats").textContent = "正在读取会话…";
    $("chatPages").replaceChildren();
    try {
      const data = await adminRequest(root() + "?deleted=" + deleted() + "&page=" + n);
      if (version !== listVersion) return;
      if (!data.items.length && n > 1) return loadChats(n-1, message);
      $("chats").replaceChildren(...data.items.map(item => card(item, n)));
      if (!data.items.length) $("chats").append(element("section", deleted() ? "没有已删除的会话。" : "没有正常会话。"));
      if (n > 1 || data.hasMore) $("chatPages").append(...pages(n, data.hasMore, loadChats));
    } catch (e) { if (version === listVersion) $("chats").textContent = e.message; }
  }
  function confirmChange(item, n) {
    const restore = !!item.deletedAt, action = restore ? "恢复" : "软删除";
    const url = root() + "/" + item.id + (restore ? "/restore" : "");
    $("changeTitle").textContent = action + "答疑会话";
    $("changeChat").textContent = item.title || "未命名会话";
    $("changeDetails").textContent = studentLabel(student) + " · " + item.id;
    $("changeHint").textContent = restore ? "恢复后，学生和已授权的 Agent 将可以再次查看此会话。" :
      "学生和 Agent 将无法再查看此会话及其图片。可在「已删除」中恢复。";
    $("confirmChange").textContent = "确认" + action;
    $("confirmChange").className = restore ? "primary" : "danger";
    $("reason").value = "";
    $("changeError").textContent = "";
    $("changeForm").onsubmit = async e => {
      e.preventDefault();
      if ($("confirmChange").disabled) return;
      $("confirmChange").disabled = $("cancelChange").disabled = $("reason").disabled = true;
      try {
        await adminRequest(url, restore ? "POST" : "DELETE", {reason:$("reason").value.trim()});
        $("change").close();
        loadChats(n, restore ? "已恢复，可在「正常会话」中查看。" : "已软删除，可在「已删除」中恢复。");
      } catch (err) { $("changeError").textContent = err.message; }
      finally { $("confirmChange").disabled = $("cancelChange").disabled = $("reason").disabled = false; }
    };
    $("change").showModal();
    $("cancelChange").focus();
  }
  $("change").oncancel = e => { if ($("confirmChange").disabled) e.preventDefault(); };
  $("cancelChange").onclick = () => $("change").close();
  $("findStudent").onsubmit = e => { e.preventDefault(); find($("studentQuery").value.trim(), 1); };
  $("studentQuery").oninput = resetStudent;
  $("visibility").onchange = $("reloadChats").onclick = () => loadChats(1);
}
tutoringPanel();
init();
