const state = {
  subjects: [],
  notices: [],
  students: [],
  selectedSubject: "all",
  search: "",
  selectedStudents: [],
  selectedKind: "改错",
  pickerSelection: new Set(),
  editingNoticeId: null,
  admin: { configured: false, authorized: false }
};

const KINDS = ["改错", "去老师办公室"];

const subjectNav = document.querySelector("#subject-nav");
const noticeList = document.querySelector("#notice-list");
const searchInput = document.querySelector("#search-input");
const noticeDialog = document.querySelector("#notice-dialog");
const studentDialog = document.querySelector("#student-dialog");
const studentPickerDialog = document.querySelector("#student-picker-dialog");
const deleteStudentDialog = document.querySelector("#delete-student-dialog");
const editNoticeDialog = document.querySelector("#edit-notice-dialog");
const confirmDialog = document.querySelector("#confirm-dialog");
const alarmDialog = document.querySelector("#alarm-dialog");
const alarmSettingsDialog = document.querySelector("#alarm-settings-dialog");
const addAlarmDialog = document.querySelector("#add-alarm-dialog");
const adminPasswordDialog = document.querySelector("#admin-password-dialog");
const adminPasswordForm = document.querySelector("#admin-password-form");
const adminSettingsDialog = document.querySelector("#admin-settings-dialog");
const changePasswordDialog = document.querySelector("#change-password-dialog");
const changePasswordForm = document.querySelector("#change-password-form");
const noticeForm = document.querySelector("#notice-form");
const studentForm = document.querySelector("#student-form");
const toast = document.querySelector("#toast");
let toastTimeout;
let returnToNoticeForm = false;
let pendingStudentOnReturn = null;
let confirmResolver = null;
let adminPromptPromise = null;
let adminPromptResolver = null;
let adminPromptMode = "login";

function escapeHtml(value) {
  return String(value).replace(/[&<>"']/g, (character) => ({
    "&": "&amp;",
    "<": "&lt;",
    ">": "&gt;",
    '"': "&quot;",
    "'": "&#39;"
  })[character]);
}

async function request(url, options) {
  let response = await fetch(url, options);
  if (response.status === 401 && !url.startsWith("/api/auth/")) {
    state.admin.authorized = false;
    renderAdminButton();
    const authorized = await requestAdminAccess();
    if (!authorized) throw new Error("已取消管理员验证。");
    response = await fetch(url, options);
  }
  if (!response.ok) {
    let message = `请求失败（${response.status}）`;
    try {
      const body = await response.json();
      if (body.message) message = body.message;
    } catch (error) {
      console.error("Could not read the error response.", error);
    }
    throw new Error(message);
  }
  return response.status === 204 ? null : response.json();
}

function renderAdminButton() {
  const button = document.querySelector("#admin-button");
  button.textContent = state.admin.authorized ? "家长设置 · 已解锁" : "家长设置";
  button.classList.toggle("unlocked", state.admin.authorized);
}

function requestAdminAccess(force = false) {
  if (state.admin.authorized && !force) return Promise.resolve(true);
  if (adminPromptPromise) return adminPromptPromise;

  adminPromptMode = state.admin.configured ? "login" : "setup";
  document.querySelector("#admin-password-title").textContent =
    adminPromptMode === "setup" ? "设置管理员密码" : "家长验证";
  document.querySelector("#admin-password-description").textContent =
    adminPromptMode === "setup"
      ? "首次使用请设置管理员密码。密码至少 8 个字符，请妥善保管。"
      : "输入管理员密码后才能发布通知或修改班级名单。";
  document.querySelector("#admin-password-input").autocomplete =
    adminPromptMode === "setup" ? "new-password" : "current-password";
  document.querySelector("#admin-password-submit").innerHTML =
    adminPromptMode === "setup" ? "设置并解锁 <span>↗</span>" : "验证密码 <span>↗</span>";
  document.querySelector("#admin-password-error").textContent = "";
  adminPasswordForm.reset();
  adminPasswordDialog.showModal();
  document.querySelector("#admin-password-input").focus();

  adminPromptPromise = new Promise((resolve) => {
    adminPromptResolver = resolve;
  });
  return adminPromptPromise;
}

function finishAdminPrompt(authorized, closeDialog = true) {
  const resolve = adminPromptResolver;
  adminPromptResolver = null;
  adminPromptPromise = null;
  if (closeDialog && adminPasswordDialog.open) adminPasswordDialog.close();
  resolve?.(authorized);
}

function getSubject(subjectId) {
  return state.subjects.find((subject) => subject.id === subjectId);
}

function getNoticeKind(notice) {
  return KINDS.includes(notice.kind) ? notice.kind : "改错";
}

function renderNavigation() {
  const allButton = subjectNav.querySelector('[data-subject="all"]');
  subjectNav.replaceChildren(allButton);
  state.subjects.forEach((subject) => {
    const count = state.notices.filter((notice) => notice.subjectId === subject.id).length;
    const button = document.createElement("button");
    button.type = "button";
    button.className = "nav-item";
    button.dataset.subject = subject.id;
    button.innerHTML = `
      <span class="nav-icon" style="--subject-color:${escapeHtml(subject.color)};--subject-bg:${escapeHtml(subject.background)}">${escapeHtml(subject.shortName)}</span>
      <span>${escapeHtml(subject.name)}</span><span class="nav-count">${count}</span>`;
    subjectNav.append(button);
  });
  document.querySelector("#all-count").textContent = state.notices.length;
  document.querySelectorAll("#notice-subject option:not(:first-child)").forEach((option) => option.remove());
  state.subjects.forEach((subject) => {
    const option = document.createElement("option");
    option.value = subject.id;
    option.textContent = subject.name;
    document.querySelector("#notice-subject").append(option);
  });
  subjectNav.querySelectorAll(".nav-item").forEach((button) => {
    button.classList.toggle("active", button.dataset.subject === state.selectedSubject);
  });
  const activeSubject = getSubject(state.selectedSubject);
  document.querySelector("#breadcrumb-current").textContent = activeSubject?.name ?? "全部通知";
}

function renderStudents() {
  document.querySelector("#student-total").textContent = state.students.length;
  document.querySelector("#hero-student-count").textContent = state.students.length;
}

function getVisibleNotices() {
  const query = state.search.trim().toLocaleLowerCase();
  return state.notices
    .filter((notice) => state.selectedSubject === "all" || notice.subjectId === state.selectedSubject)
    .filter((notice) => {
      if (!query) return true;
      const subject = getSubject(notice.subjectId);
      return [subject?.name, notice.students.join(" "), notice.content, getNoticeKind(notice)]
        .join(" ")
        .toLocaleLowerCase()
        .includes(query);
    });
}

function formatDate(value) {
  return new Intl.DateTimeFormat("zh-CN", {
    month: "long",
    day: "numeric",
    hour: "2-digit",
    minute: "2-digit"
  }).format(new Date(value));
}

function renderNotices() {
  const visibleNotices = getVisibleNotices();
  noticeList.innerHTML = visibleNotices.map((notice, index) => {
    const subject = getSubject(notice.subjectId);
    if (!subject) return "";
    const names = notice.students ?? [];
    if (names.length === 0) return "";
    const kind = getNoticeKind(notice);
    const kindIcon = kind === "改错" ? "✎" : "➜";
    const content = notice.content
      ? `<p class="notice-content">${escapeHtml(notice.content)}</p>`
      : "";
    return `
      <article class="notice-item" style="--subject-color:${escapeHtml(subject.color)};--subject-bg:${escapeHtml(subject.background)};--item-delay:${Math.min(index, 9) * 35}ms">
        <div class="notice-avatar">${escapeHtml(names[0].trim().slice(0, 1))}</div>
        <div class="notice-main">
          <div class="notice-topline"><span class="subject-badge">${escapeHtml(subject.name)}</span><span class="notice-kind"><span>${kindIcon}</span> ${escapeHtml(kind)}</span></div>
          <h3>${escapeHtml(names.join("、"))}<span>同学${escapeHtml(kind)}</span></h3>
          ${content}
          <div class="notice-time"><span class="time-dot"></span>${escapeHtml(formatDate(notice.createdAt))}</div>
        </div>
        <button class="delete-button" type="button" data-notice-id="${escapeHtml(notice.id)}" aria-label="删除通知" title="永久删除通知">
          <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M4 7h16M9 7V4h6v3m3 0-1 13H7L6 7m4 4v5m4-5v5"></path></svg>
        </button>
        <button class="edit-button" type="button" data-edit-id="${escapeHtml(notice.id)}" aria-label="编辑通知">编辑</button>
      </article>`;
  }).join("");

  const today = new Date();
  const todayCount = state.notices.filter((notice) => {
    const created = new Date(notice.createdAt);
    return created.getFullYear() === today.getFullYear()
      && created.getMonth() === today.getMonth()
      && created.getDate() === today.getDate();
  }).length;
  document.querySelector("#notice-total").textContent = state.notices.length;
  document.querySelector("#today-total").textContent = todayCount;
  document.querySelector("#all-count").textContent = state.notices.length;
  document.querySelector("#result-count").textContent = `${visibleNotices.length} 条通知`;
  document.querySelector("#empty-state").hidden = visibleNotices.length > 0;
  noticeList.hidden = visibleNotices.length === 0;

  const searching = Boolean(state.search.trim());
  document.querySelector("#empty-title").textContent = searching ? "没有找到相关通知" : "还没有通知";
  document.querySelector("#empty-description").textContent = searching
    ? "试试其他关键词，或切换学科分类。"
    : "发布第一条同学通知，记录班级里的小进步。";
  document.querySelector("#empty-add-button").hidden = searching;
  document.querySelector("#clear-search-button").hidden = !searching;
  const subject = getSubject(state.selectedSubject);
  document.querySelector("#notice-heading").innerHTML =
    `${subject ? `${escapeHtml(subject.name)} · ` : ""}最新通知 <span class="heading-sparkle">✳</span>`;
  document.querySelector("#notice-subtitle").textContent = subject
    ? `查看${subject.name}的同学通知`
    : searching ? `搜索“${escapeHtml(state.search)}”的通知` : "每一条通知，都是认真学习的记录";
}

function showToast(message) {
  toast.textContent = message;
  toast.classList.add("visible");
  clearTimeout(toastTimeout);
  toastTimeout = setTimeout(() => toast.classList.remove("visible"), 2600);
}

function renderSelectedStudents() {
  const container = document.querySelector("#selected-students");
  container.replaceChildren(...state.selectedStudents.map((name) => {
    const chip = document.createElement("span");
    chip.className = "student-chip";
    const label = document.createElement("span");
    label.textContent = name;
    const remove = document.createElement("button");
    remove.type = "button";
    remove.textContent = "×";
    remove.setAttribute("aria-label", `移除 ${name}`);
    remove.addEventListener("click", () => {
      state.selectedStudents = state.selectedStudents.filter((item) => item !== name);
      renderSelectedStudents();
    });
    chip.append(label, remove);
    return chip;
  }));
}

function renderKindSwitch() {
  document.querySelectorAll("#kind-switch .kind-option").forEach((button) => {
    button.classList.toggle("active", button.dataset.kind === state.selectedKind);
  });
}

function openDialog() {
  document.querySelector("#form-error").textContent = "";
  document.querySelector("#student-select-error").textContent = "";
  state.selectedStudents = [];
  state.selectedKind = "改错";
  noticeForm.reset();
  renderSelectedStudents();
  renderKindSwitch();
  noticeDialog.showModal();
  document.querySelector("#notice-subject").focus();
}

function openStudentDialog(fromNoticeForm = false) {
  returnToNoticeForm = fromNoticeForm;
  pendingStudentOnReturn = null;
  document.querySelector("#student-form-error").textContent = "";
  studentForm.reset();
  studentDialog.showModal();
  document.querySelector("#new-student-name").focus();
}

function updatePickerCount() {
  document.querySelector("#picker-count").textContent = `已选 ${state.pickerSelection.size} 位同学`;
}

function renderPicker() {
  const grid = document.querySelector("#picker-grid");
  grid.replaceChildren(...state.students.map((name) => {
    const button = document.createElement("button");
    button.type = "button";
    button.className = state.pickerSelection.has(name) ? "picker-item selected" : "picker-item";
    const square = document.createElement("span");
    square.className = "picker-square";
    const label = document.createElement("span");
    label.textContent = name;
    button.append(square, label);
    button.addEventListener("click", () => {
      if (state.pickerSelection.has(name)) {
        state.pickerSelection.delete(name);
      } else {
        state.pickerSelection.add(name);
      }
      button.classList.toggle("selected", state.pickerSelection.has(name));
      updatePickerCount();
    });
    return button;
  }));
  updatePickerCount();
}

function openStudentPicker() {
  state.pickerSelection = new Set(state.selectedStudents);
  document.querySelector("#student-select-error").textContent = "";
  renderPicker();
  studentPickerDialog.showModal();
}

function renderDeleteStudentGrid() {
  const grid = document.querySelector("#delete-student-grid");
  if (state.students.length === 0) {
    const empty = document.createElement("span");
    empty.className = "picker-count";
    empty.textContent = "名单里还没有同学";
    grid.replaceChildren(empty);
    return;
  }
  grid.replaceChildren(...state.students.map((name) => {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "picker-item roster-item";
    const label = document.createElement("span");
    label.textContent = name;
    const hint = document.createElement("span");
    hint.className = "picker-count";
    hint.textContent = "删除";
    button.append(label, hint);
    button.addEventListener("click", async () => {
      const confirmed = await askConfirm({
        title: "是否确认删除",
        message: `确定把“${name}”从同学名单中删除吗？已发布的通知不会受到影响。`,
        okText: "确认删除",
        cancelText: "取消"
      });
      if (!confirmed) return;
      try {
        await request(`/api/students/${encodeURIComponent(name)}`, { method: "DELETE" });
        state.students = state.students.filter((student) => student !== name);
        state.selectedStudents = state.selectedStudents.filter((student) => student !== name);
        renderStudents();
        renderDeleteStudentGrid();
        renderSelectedStudents();
        showToast(`${name}已从名单中删除`);
      } catch (error) {
        console.error(error);
        showToast(error.message);
      }
    });
    return button;
  }));
}

function renderEditNotice(notice) {
  const kind = getNoticeKind(notice);
  document.querySelector("#edit-notice-intro").textContent = kind === "改错"
    ? "点击同学姓名标记完成改错，完成后会从这条通知中移除。"
    : "点击同学姓名标记已去过老师办公室，完成后会从这条通知中移除。";
  const grid = document.querySelector("#edit-notice-grid");
  grid.replaceChildren(...notice.students.map((name) => {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "picker-item roster-item";
    const label = document.createElement("span");
    label.textContent = name;
    const hint = document.createElement("span");
    hint.className = "picker-count";
    hint.textContent = "已完成";
    button.append(label, hint);
    button.addEventListener("click", async () => {
      const confirmed = await askConfirm({
        title: kind === "改错" ? "是否已完成改错？" : "是否已去过老师办公室？",
        message: kind === "改错"
          ? `“${name}”的改错已经完成了吗？完成后会从这条通知中移除。`
          : `“${name}”已经去过老师办公室了吗？完成后会从这条通知中移除。`,
        okText: "是",
        cancelText: "否"
      });
      if (confirmed) await completeNoticeStudent(notice, name);
    });
    return button;
  }));
}

async function completeNoticeStudent(notice, name) {
  try {
    await request(`/api/notices/${encodeURIComponent(notice.id)}/students/${encodeURIComponent(name)}`, {
      method: "DELETE"
    });
    notice.students = notice.students.filter((student) => student !== name);
    if (notice.students.length === 0) {
      state.notices = state.notices.filter((item) => item.id !== notice.id);
      editNoticeDialog.close();
      renderNavigation();
      renderNotices();
      showToast("这条通知的同学都已完成，通知已自动删除");
      return;
    }
    renderNavigation();
    renderNotices();
    renderEditNotice(notice);
    showToast(`${name}已完成，已从通知中移除`);
  } catch (error) {
    console.error(error);
    showToast(error.message);
  }
}

function askConfirm({ title, message, okText = "确认", cancelText = "取消" }) {
  document.querySelector("#confirm-title").textContent = title;
  document.querySelector("#confirm-message").textContent = message;
  document.querySelector("#confirm-ok").textContent = okText;
  document.querySelector("#confirm-cancel").textContent = cancelText;
  confirmDialog.showModal();
  return new Promise((resolve) => {
    confirmResolver = resolve;
  });
}

function resolveConfirm(value) {
  const resolver = confirmResolver;
  confirmResolver = null;
  if (confirmDialog.open) confirmDialog.close();
  if (resolver) resolver(value);
}

// 提醒规则保存在服务端，程序即使在没有浏览器页面时也能到点播报并打开主窗口。
const ALARM_STORAGE_KEY = "srbf-alarm-rules-v1";
const WEEK_DAY_NAMES = ["日", "一", "二", "三", "四", "五", "六"];
let alarmRules = [];
let alarmDeleteMode = false;
let addAlarmDays = new Set([1, 2, 3, 4, 5]);

function readLegacyAlarmRules() {
  try {
    const saved = JSON.parse(localStorage.getItem(ALARM_STORAGE_KEY) || "null");
    return Array.isArray(saved)
      ? saved.filter((rule) => /^\d{2}:\d{2}$/.test(rule.time) && Array.isArray(rule.days))
      : [];
  } catch (error) {
    console.error("Could not read legacy alarm rules.", error);
    return [];
  }
}

async function loadAlarmRules() {
  let rules = await request("/api/alarms");
  const legacyRules = readLegacyAlarmRules();
  for (const rule of legacyRules) {
    const days = [...new Set(rule.days)].sort((a, b) => a - b);
    const exists = rules.some((item) => item.time === rule.time
      && [...item.days].sort((a, b) => a - b).join(",") === days.join(","));
    if (!exists) {
      await request("/api/alarms", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ time: rule.time, days })
      });
    }
  }
  if (legacyRules.length > 0) {
    localStorage.removeItem(ALARM_STORAGE_KEY);
    rules = await request("/api/alarms");
  }
  alarmRules = rules;
}

function formatAlarmDays(days) {
  const sorted = [...days].sort((a, b) => a - b);
  if (sorted.length === 7) return "每天";
  if (sorted.join(",") === "1,2,3,4,5") return "工作日";
  if (sorted.join(",") === "0,6") return "周末";
  return sorted.map((day) => `周${WEEK_DAY_NAMES[day]}`).join("、");
}

function getNextAlarmText() {
  if (alarmRules.length === 0) return "还没有设置提醒";
  const now = new Date();
  const candidates = [];
  for (let offset = 0; offset < 8; offset++) {
    const date = new Date(now);
    date.setDate(now.getDate() + offset);
    alarmRules.forEach((rule) => {
      if (!rule.days.includes(date.getDay())) return;
      const [hour, minute] = rule.time.split(":").map(Number);
      const candidate = new Date(date);
      candidate.setHours(hour, minute, 0, 0);
      if (candidate > now) candidates.push(candidate);
    });
  }
  candidates.sort((a, b) => a - b);
  if (candidates.length === 0) return "还没有设置提醒";
  const next = candidates[0];
  return `下一次：周${WEEK_DAY_NAMES[next.getDay()]} ${String(next.getHours()).padStart(2, "0")}:${String(next.getMinutes()).padStart(2, "0")}`;
}

function renderAlarmRules() {
  const list = document.querySelector("#alarm-rule-list");
  const sorted = [...alarmRules].sort((a, b) => a.time.localeCompare(b.time));
  if (sorted.length === 0) {
    const empty = document.createElement("div");
    empty.className = "alarm-rule-empty";
    empty.textContent = "还没有时间点，点击「添加时间点」设置第一个提醒。";
    list.replaceChildren(empty);
  } else {
    list.replaceChildren(...sorted.map((rule) => {
      const row = document.createElement("div");
      row.className = alarmDeleteMode ? "alarm-rule-item deleting" : "alarm-rule-item";
      const time = document.createElement("span");
      time.className = "alarm-rule-time";
      time.textContent = rule.time;
      const days = document.createElement("span");
      days.className = "alarm-rule-days";
      days.textContent = formatAlarmDays(rule.days);
      row.append(time, days);
      if (alarmDeleteMode) {
        const remove = document.createElement("button");
        remove.type = "button";
        remove.className = "alarm-rule-remove";
        remove.textContent = "×";
        remove.setAttribute("aria-label", `删除 ${rule.time} 的提醒`);
        remove.addEventListener("click", async () => {
          const confirmed = await askConfirm({
            title: "删除这个提醒？",
            message: `确定删除 ${rule.time}（${formatAlarmDays(rule.days)}）的定时提醒吗？`,
            okText: "确认删除",
            cancelText: "保留"
          });
          if (!confirmed) return;
          remove.disabled = true;
          try {
            await request(`/api/alarms/${encodeURIComponent(rule.id)}`, { method: "DELETE" });
            alarmRules = alarmRules.filter((item) => item.id !== rule.id);
            if (alarmRules.length === 0) alarmDeleteMode = false;
            renderAlarmRules();
            showToast(`已删除 ${rule.time} 的提醒`);
          } catch (error) {
            remove.disabled = false;
            showToast(error.message);
          }
        });
        row.append(remove);
      }
      return row;
    }));
  }
  document.querySelector("#alarm-next").textContent = getNextAlarmText();
  const deleteButton = document.querySelector("#alarm-delete-mode");
  deleteButton.textContent = alarmDeleteMode ? "完成" : "删除时间点";
  deleteButton.disabled = alarmRules.length === 0 && !alarmDeleteMode;
}

async function openAlarmSettings() {
  try {
    await loadAlarmRules();
  } catch (error) {
    showToast(error.message);
    return;
  }
  alarmDeleteMode = false;
  renderAlarmRules();
  alarmSettingsDialog.showModal();
}

function openAddAlarm() {
  addAlarmDays = new Set([1, 2, 3, 4, 5]);
  document.querySelector("#alarm-time-input").value = "20:00";
  document.querySelector("#add-alarm-error").textContent = "";
  renderAddAlarmDays();
  addAlarmDialog.showModal();
}

function renderAddAlarmDays() {
  document.querySelectorAll("#alarm-day-picker [data-day]").forEach((button) => {
    button.classList.toggle("active", addAlarmDays.has(Number(button.dataset.day)));
  });
}

async function saveAddAlarm() {
  const time = document.querySelector("#alarm-time-input").value;
  const error = document.querySelector("#add-alarm-error");
  if (!time) {
    error.textContent = "请选择提醒时间。";
    return;
  }
  if (addAlarmDays.size === 0) {
    error.textContent = "请至少选择一个星期。";
    return;
  }
  const sameTimeRules = alarmRules.filter((rule) => rule.time === time);
  const duplicate = sameTimeRules.some((rule) =>
    [...rule.days].sort().join(",") === [...addAlarmDays].sort().join(","));
  if (duplicate) {
    error.textContent = "这个提醒已经存在了。";
    return;
  }
  if (sameTimeRules.some((rule) => rule.days.some((day) => addAlarmDays.has(day)))) {
    error.textContent = "这个时间点的部分星期已经设置过提醒了。";
    return;
  }
  const saveButton = document.querySelector("#add-alarm-confirm");
  if (saveButton.disabled) return;
  saveButton.disabled = true;
  try {
    const rule = await request("/api/alarms", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ time, days: [...addAlarmDays] })
    });
    alarmRules.push(rule);
    addAlarmDialog.close();
    alarmDeleteMode = false;
    renderAlarmRules();
    showToast(`已添加 ${time} 的提醒`);
  } catch (requestError) {
    error.textContent = requestError.message;
  } finally {
    saveButton.disabled = false;
  }
}

function getUnfinishedStudents() {
  const names = new Set();
  state.notices
    .filter((notice) => getNoticeKind(notice) === "改错")
    .forEach((notice) => notice.students.forEach((name) => names.add(name)));
  return [...names];
}

function showAlarm(names) {
  const list = document.querySelector("#alarm-names");
  if (names.length === 0) {
    const empty = document.createElement("span");
    empty.className = "alarm-name";
    empty.textContent = "当前没有未完成改错的同学";
    list.replaceChildren(empty);
  } else {
    list.replaceChildren(...names.map((name) => {
      const item = document.createElement("span");
      item.className = "alarm-name";
      item.textContent = name;
      return item;
    }));
  }
  if (!alarmDialog.open) alarmDialog.showModal();
}

function showRequestedAlarm() {
  const url = new URL(window.location.href);
  if (!url.searchParams.has("reminder")) return;
  showAlarm(getUnfinishedStudents());
  url.searchParams.delete("reminder");
  window.history.replaceState({}, "", url);
}

function setDate() {
  const now = new Date();
  document.querySelector("#date-label").textContent = new Intl.DateTimeFormat("zh-CN", {
    month: "long",
    day: "numeric",
    weekday: "long"
  }).format(now);
  document.querySelector("#today-label").textContent = "认真订正，让每一次进步都被看见";
}

async function initialize() {
  setDate();
  try {
    const [subjects, notices, students, authStatus] = await Promise.all([
      request("/api/subjects"),
      request("/api/notices"),
      request("/api/students"),
      request("/api/auth/status")
    ]);
    if (!Array.isArray(subjects) || subjects.length !== 7 || !Array.isArray(notices) || !Array.isArray(students)) {
      throw new Error("通知栏数据格式不正确");
    }
    state.subjects = subjects;
    state.notices = notices;
    state.students = students;
    state.admin = authStatus;
    renderAdminButton();
    renderNavigation();
    renderStudents();
    renderNotices();
    showRequestedAlarm();
  } catch (error) {
    console.error(error);
    document.querySelector("#error-state").hidden = false;
  }
}

subjectNav.addEventListener("click", (event) => {
  const button = event.target.closest("[data-subject]");
  if (!button) return;
  state.selectedSubject = button.dataset.subject;
  subjectNav.querySelectorAll(".nav-item").forEach((item) => {
    item.classList.toggle("active", item === button);
  });
  document.querySelector("#breadcrumb-current").textContent = getSubject(state.selectedSubject)?.name ?? "全部通知";
  renderNotices();
});

searchInput.addEventListener("input", () => {
  state.search = searchInput.value;
  renderNotices();
});

noticeList.addEventListener("click", async (event) => {
  const editButton = event.target.closest("[data-edit-id]");
  if (editButton) {
    const notice = state.notices.find((item) => item.id === editButton.dataset.editId);
    if (!notice) return;
    state.editingNoticeId = notice.id;
    renderEditNotice(notice);
    editNoticeDialog.showModal();
    return;
  }
  const button = event.target.closest("[data-notice-id]");
  if (!button) return;
  const notice = state.notices.find((item) => item.id === button.dataset.noticeId);
  if (!notice) return;
  const confirmed = await askConfirm({
    title: "是否确认删除",
    message: `确定永久删除“${notice.students.join("、")}同学${getNoticeKind(notice)}”这条通知吗？删除后无法恢复。`,
    okText: "确认删除",
    cancelText: "取消"
  });
  if (!confirmed) return;
  if (!await requestAdminAccess(true)) return;
  button.disabled = true;
  try {
    await request(`/api/notices/${encodeURIComponent(notice.id)}`, { method: "DELETE" });
    state.notices = state.notices.filter((item) => item.id !== notice.id);
    renderNavigation();
    renderNotices();
    showToast("通知已永久删除");
  } catch (error) {
    button.disabled = false;
    console.error(error);
    showToast(error.message);
  }
});

document.querySelector("#add-notice-button").addEventListener("click", openDialog);
document.querySelector("#empty-add-button").addEventListener("click", openDialog);
document.querySelector("#manage-students-button").addEventListener("click", () => openStudentDialog());
document.querySelector("#delete-students-button").addEventListener("click", () => {
  renderDeleteStudentGrid();
  deleteStudentDialog.showModal();
});
document.querySelector("#add-student-inline").addEventListener("click", () => openStudentDialog(true));
document.querySelector("#open-student-picker").addEventListener("click", openStudentPicker);
document.querySelector("#student-picker-close").addEventListener("click", () => studentPickerDialog.close());
document.querySelector("#picker-confirm").addEventListener("click", () => {
  state.selectedStudents = state.students.filter((name) => state.pickerSelection.has(name));
  renderSelectedStudents();
  document.querySelector("#student-select-error").textContent = "";
  studentPickerDialog.close();
});
document.querySelector("#kind-switch").addEventListener("click", (event) => {
  const button = event.target.closest("[data-kind]");
  if (!button) return;
  state.selectedKind = button.dataset.kind;
  renderKindSwitch();
});
document.querySelector("#dialog-close").addEventListener("click", () => noticeDialog.close());
document.querySelector("#student-dialog-close").addEventListener("click", () => studentDialog.close());
document.querySelector("#delete-student-close").addEventListener("click", () => deleteStudentDialog.close());
document.querySelector("#edit-notice-close").addEventListener("click", () => editNoticeDialog.close());
document.querySelector("#confirm-ok").addEventListener("click", () => resolveConfirm(true));
document.querySelector("#confirm-cancel").addEventListener("click", () => resolveConfirm(false));
confirmDialog.addEventListener("close", () => {
  if (!confirmResolver) return;
  const resolver = confirmResolver;
  confirmResolver = null;
  resolver(false);
});
document.querySelector("#alarm-close").addEventListener("click", () => alarmDialog.close());
document.querySelector("#admin-button").addEventListener("click", async () => {
  if (!state.admin.authorized) {
    await requestAdminAccess();
    return;
  }
  adminSettingsDialog.showModal();
});
document.querySelector("#admin-password-close").addEventListener("click", () => adminPasswordDialog.close());
document.querySelector("#admin-password-cancel").addEventListener("click", () => adminPasswordDialog.close());
adminPasswordDialog.addEventListener("close", () => finishAdminPrompt(false, false));
adminPasswordForm.addEventListener("submit", async (event) => {
  event.preventDefault();
  const submitButton = document.querySelector("#admin-password-submit");
  const error = document.querySelector("#admin-password-error");
  const password = new FormData(adminPasswordForm).get("password");
  error.textContent = "";
  submitButton.disabled = true;
  try {
    const endpoint = adminPromptMode === "setup" ? "/api/auth/setup" : "/api/auth/login";
    await request(endpoint, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ password })
    });
    state.admin = { configured: true, authorized: true };
    renderAdminButton();
    finishAdminPrompt(true);
  } catch (requestError) {
    error.textContent = requestError.message;
  } finally {
    submitButton.disabled = false;
  }
});
document.querySelector("#admin-settings-close").addEventListener("click", () => adminSettingsDialog.close());
document.querySelector("#change-password-button").addEventListener("click", () => {
  adminSettingsDialog.close();
  document.querySelector("#change-password-error").textContent = "";
  changePasswordForm.reset();
  changePasswordDialog.showModal();
  document.querySelector("#current-password-input").focus();
});
document.querySelector("#lock-admin-button").addEventListener("click", async () => {
  try {
    await request("/api/auth/logout", { method: "POST" });
    state.admin.authorized = false;
    renderAdminButton();
    adminSettingsDialog.close();
    showToast("管理员功能已锁定");
  } catch (error) {
    showToast(error.message);
  }
});
document.querySelector("#change-password-close").addEventListener("click", () => changePasswordDialog.close());
document.querySelector("#change-password-cancel").addEventListener("click", () => changePasswordDialog.close());
changePasswordForm.addEventListener("submit", async (event) => {
  event.preventDefault();
  const formError = document.querySelector("#change-password-error");
  const submitButton = changePasswordForm.querySelector(".submit-button");
  const formData = new FormData(changePasswordForm);
  const currentPassword = formData.get("currentPassword");
  const newPassword = formData.get("newPassword");
  if (newPassword !== document.querySelector("#confirm-password-input").value) {
    formError.textContent = "两次输入的新密码不一致。";
    return;
  }

  formError.textContent = "";
  submitButton.disabled = true;
  try {
    await request("/api/auth/change-password", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ currentPassword, newPassword })
    });
    changePasswordForm.reset();
    changePasswordDialog.close();
    state.admin = { configured: true, authorized: true };
    renderAdminButton();
    showToast("管理员密码已更新");
  } catch (error) {
    formError.textContent = error.message;
  } finally {
    submitButton.disabled = false;
  }
});
changePasswordDialog.addEventListener("click", (event) => {
  if (event.target === changePasswordDialog) changePasswordDialog.close();
});
adminSettingsDialog.addEventListener("click", (event) => {
  if (event.target === adminSettingsDialog) adminSettingsDialog.close();
});
document.querySelector("#alarm-settings-button").addEventListener("click", openAlarmSettings);
document.querySelector("#alarm-settings-close").addEventListener("click", () => alarmSettingsDialog.close());
document.querySelector("#alarm-add-button").addEventListener("click", openAddAlarm);
document.querySelector("#alarm-preview-button").addEventListener("click", async () => {
  try {
    await request("/api/alarms/preview", { method: "POST" });
    showToast("正在通过系统语音播报，请检查系统音量");
  } catch (error) {
    showToast(error.message);
  }
});
document.querySelector("#alarm-delete-mode").addEventListener("click", () => {
  alarmDeleteMode = !alarmDeleteMode;
  renderAlarmRules();
});
document.querySelector("#add-alarm-close").addEventListener("click", () => addAlarmDialog.close());
document.querySelector("#add-alarm-confirm").addEventListener("click", saveAddAlarm);
document.querySelector("#alarm-day-picker").addEventListener("click", (event) => {
  const button = event.target.closest("[data-day]");
  if (!button) return;
  const day = Number(button.dataset.day);
  if (addAlarmDays.has(day)) addAlarmDays.delete(day);
  else addAlarmDays.add(day);
  renderAddAlarmDays();
});
alarmSettingsDialog.addEventListener("click", (event) => {
  if (event.target === alarmSettingsDialog) alarmSettingsDialog.close();
});
addAlarmDialog.addEventListener("click", (event) => {
  if (event.target === addAlarmDialog) addAlarmDialog.close();
});
document.querySelector("#today-button").addEventListener("click", () => {
  state.selectedSubject = "all";
  state.search = "";
  searchInput.value = "";
  renderNavigation();
  renderNotices();
});
document.querySelector("#clear-search-button").addEventListener("click", () => {
  state.search = "";
  searchInput.value = "";
  renderNotices();
  searchInput.focus();
});
noticeDialog.addEventListener("click", (event) => {
  if (event.target === noticeDialog) noticeDialog.close();
});
studentDialog.addEventListener("click", (event) => {
  if (event.target === studentDialog) studentDialog.close();
});
studentPickerDialog.addEventListener("click", (event) => {
  if (event.target === studentPickerDialog) studentPickerDialog.close();
});
deleteStudentDialog.addEventListener("click", (event) => {
  if (event.target === deleteStudentDialog) deleteStudentDialog.close();
});
editNoticeDialog.addEventListener("click", (event) => {
  if (event.target === editNoticeDialog) editNoticeDialog.close();
});
alarmDialog.addEventListener("click", (event) => {
  if (event.target === alarmDialog) alarmDialog.close();
});
studentDialog.addEventListener("close", () => {
  if (!returnToNoticeForm) return;
  returnToNoticeForm = false;
  noticeDialog.showModal();
  if (pendingStudentOnReturn && !state.selectedStudents.includes(pendingStudentOnReturn)) {
    state.selectedStudents.push(pendingStudentOnReturn);
    renderSelectedStudents();
  }
  pendingStudentOnReturn = null;
});

studentForm.addEventListener("submit", async (event) => {
  event.preventDefault();
  const submitButton = studentForm.querySelector(".submit-button");
  const formError = document.querySelector("#student-form-error");
  const name = new FormData(studentForm).get("name");
  formError.textContent = "";
  submitButton.disabled = true;
  try {
    const result = await request("/api/students", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ name })
    });
    if (result.added) {
      state.students.push(result.name);
      renderStudents();
      showToast(`${result.name}已添加到同学名单`);
    } else {
      showToast(`${result.name}已经在同学名单中`);
    }
    pendingStudentOnReturn = result.name;
    studentForm.reset();
    studentDialog.close();
  } catch (error) {
    formError.textContent = error.message;
  } finally {
    submitButton.disabled = false;
  }
});

noticeForm.addEventListener("submit", async (event) => {
  event.preventDefault();
  const submitButton = noticeForm.querySelector(".submit-button");
  const formError = document.querySelector("#form-error");
  const selectError = document.querySelector("#student-select-error");
  const formData = new FormData(noticeForm);
  formError.textContent = "";
  selectError.textContent = "";

  if (state.selectedStudents.length === 0) {
    selectError.textContent = "请至少选择一位同学。";
    return;
  }

  const payload = {
    subjectId: formData.get("subjectId"),
    studentNames: state.selectedStudents,
    kind: state.selectedKind,
    content: formData.get("content")
  };
  if (!await requestAdminAccess(true)) return;
  submitButton.disabled = true;
  try {
    const notice = await request("/api/notices", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload)
    });
    state.notices.unshift(notice);
    notice.students.forEach((name) => {
      if (!state.students.includes(name)) state.students.push(name);
    });
    state.selectedSubject = "all";
    state.search = "";
    searchInput.value = "";
    state.selectedStudents = [];
    state.selectedKind = "改错";
    noticeForm.reset();
    noticeDialog.close();
    renderStudents();
    renderNavigation();
    renderNotices();
    showToast(`${notice.students.join("、")}同学${getNoticeKind(notice)}通知已发布`);
  } catch (error) {
    formError.textContent = error.message;
  } finally {
    submitButton.disabled = false;
  }
});

document.addEventListener("keydown", (event) => {
  if ((event.metaKey || event.ctrlKey) && event.key.toLowerCase() === "k") {
    event.preventDefault();
    searchInput.focus();
  }
});

initialize();
