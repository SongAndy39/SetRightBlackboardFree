const state = {
  subjects: [],
  notices: [],
  students: [],
  selectedSubject: "all",
  search: ""
};

const subjectNav = document.querySelector("#subject-nav");
const noticeList = document.querySelector("#notice-list");
const searchInput = document.querySelector("#search-input");
const dialog = document.querySelector("#notice-dialog");
const studentDialog = document.querySelector("#student-dialog");
const noticeForm = document.querySelector("#notice-form");
const studentForm = document.querySelector("#student-form");
const toast = document.querySelector("#toast");
let toastTimeout;
let returnToNoticeForm = false;
let selectedStudentOnReturn = null;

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
  const response = await fetch(url, options);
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

function getSubject(subjectId) {
  return state.subjects.find((subject) => subject.id === subjectId);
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
  const options = document.querySelector("#student-options");
  options.replaceChildren(...state.students.map((name) => {
    const option = document.createElement("option");
    option.value = name;
    return option;
  }));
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
      return [subject?.name, notice.studentName, notice.content, "改错"]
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
    return `
      <article class="notice-item" style="--subject-color:${escapeHtml(subject.color)};--subject-bg:${escapeHtml(subject.background)};--item-delay:${Math.min(index, 9) * 35}ms">
        <div class="notice-avatar">${escapeHtml(notice.studentName.trim().slice(0, 1))}</div>
        <div class="notice-main">
          <div class="notice-topline"><span class="subject-badge">${escapeHtml(subject.name)}</span><span class="notice-kind"><span>✎</span> 改错通知</span></div>
          <h3>${escapeHtml(notice.studentName)}<span>同学改错</span></h3>
          <p class="notice-content">${escapeHtml(notice.content)}</p>
          <div class="notice-time"><span class="time-dot"></span>${escapeHtml(formatDate(notice.createdAt))}</div>
        </div>
        <button class="delete-button" type="button" data-notice-id="${escapeHtml(notice.id)}" aria-label="删除 ${escapeHtml(notice.studentName)} 的通知" title="永久删除通知">
          <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M4 7h16M9 7V4h6v3m3 0-1 13H7L6 7m4 4v5m4-5v5"></path></svg>
        </button>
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
    : "发布第一条同学改错通知，记录班级里的小进步。";
  document.querySelector("#empty-add-button").hidden = searching;
  document.querySelector("#clear-search-button").hidden = !searching;
  const subject = getSubject(state.selectedSubject);
  document.querySelector("#notice-heading").innerHTML =
    `${subject ? `${escapeHtml(subject.name)} · ` : ""}最新通知 <span class="heading-sparkle">✳</span>`;
  document.querySelector("#notice-subtitle").textContent = subject
    ? `查看${subject.name}的同学改错通知`
    : searching ? `搜索“${escapeHtml(state.search)}”的通知` : "每一条通知，都是认真学习的记录";
}

function showToast(message) {
  toast.textContent = message;
  toast.classList.add("visible");
  clearTimeout(toastTimeout);
  toastTimeout = setTimeout(() => toast.classList.remove("visible"), 2600);
}

function openDialog() {
  document.querySelector("#form-error").textContent = "";
  dialog.showModal();
  document.querySelector("#student-name").focus();
}

function openStudentDialog(keepNoticeFormOpen = false) {
  returnToNoticeForm = keepNoticeFormOpen;
  selectedStudentOnReturn = null;
  document.querySelector("#student-form-error").textContent = "";
  studentForm.reset();
  if (dialog.open) dialog.close();
  studentDialog.showModal();
  document.querySelector("#new-student-name").focus();
}

async function initialize() {
  setDate();
  try {
    const [subjects, notices, students] = await Promise.all([
      request("/api/subjects"),
      request("/api/notices"),
      request("/api/students")
    ]);
    if (!Array.isArray(subjects) || subjects.length !== 7 || !Array.isArray(notices) || !Array.isArray(students)) {
      throw new Error("通知栏数据格式不正确");
    }
    state.subjects = subjects;
    state.notices = notices;
    state.students = students;
    renderNavigation();
    renderStudents();
    renderNotices();
  } catch (error) {
    console.error(error);
    document.querySelector("#error-state").hidden = false;
  }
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
  const button = event.target.closest("[data-notice-id]");
  if (!button) return;
  const notice = state.notices.find((item) => item.id === button.dataset.noticeId);
  if (!notice || !window.confirm(`确定永久删除“${notice.studentName}同学改错”这条通知吗？删除后无法恢复。`)) return;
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
document.querySelector("#add-student-inline").addEventListener("click", () => openStudentDialog(true));
document.querySelector("#dialog-close").addEventListener("click", () => dialog.close());
document.querySelector("#student-dialog-close").addEventListener("click", () => studentDialog.close());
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
dialog.addEventListener("click", (event) => {
  if (event.target === dialog) dialog.close();
});
studentDialog.addEventListener("click", (event) => {
  if (event.target === studentDialog) studentDialog.close();
});
studentDialog.addEventListener("close", () => {
  if (!returnToNoticeForm) return;
  returnToNoticeForm = false;
  dialog.showModal();
  const nameInput = document.querySelector("#student-name");
  if (selectedStudentOnReturn) nameInput.value = selectedStudentOnReturn;
  selectedStudentOnReturn = null;
  nameInput.focus();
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
    selectedStudentOnReturn = result.name;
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
  const formData = new FormData(noticeForm);
  const payload = {
    subjectId: formData.get("subjectId"),
    studentName: formData.get("studentName"),
    content: formData.get("content")
  };
  formError.textContent = "";
  submitButton.disabled = true;
  try {
    const notice = await request("/api/notices", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload)
    });
    state.notices.unshift(notice);
    if (!state.students.includes(notice.studentName)) {
      state.students.push(notice.studentName);
      renderStudents();
    }
    state.selectedSubject = "all";
    state.search = "";
    searchInput.value = "";
    noticeForm.reset();
    dialog.close();
    renderNavigation();
    renderNotices();
    showToast(`${notice.studentName}同学的改错通知已发布`);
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
