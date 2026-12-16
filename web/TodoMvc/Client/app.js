import { LitElement, html, nothing } from 'lit';
import { repeat } from 'lit/directives/repeat.js';
import { live } from 'lit/directives/live.js';
import { load } from './zero-dom.js';
import { http } from './zero-http.js';

const today = new Date();
document.querySelector('time').textContent = today.toLocaleDateString('en-US', {
  weekday: 'long', month: 'long', day: 'numeric'
});
const tabs = ['All', 'Active', 'Completed'];
const routes = ['#/', '#/active', '#/completed'];
const currentTab = () => Math.max(0, routes.indexOf(location.hash));
const utf8 = new TextDecoder();

// JSPI makes all exports asynchronous. Read the complete view before
// asking Lit to render, and reacquire memory after any possible growth.
async function readView(m) {
  const size = await m.todo_view(currentTab());
  const start = await m.todo_view_at();
  return JSON.parse(utf8.decode(new Uint8Array(m.memory.buffer, start, size)));
}

class TodoList extends LitElement {
  static properties = {
    view: {state: true}, busy: {state: true}, failure: {state: true}
  };

  createRenderRoot() { return this; }

  connectedCallback() {
    super.connectedCallback();
    window.addEventListener('hashchange', this.followHash);
    this.refresh();
  }

  disconnectedCallback() {
    window.removeEventListener('hashchange', this.followHash);
    super.disconnectedCallback();
  }

  followHash = () => {
    if (this.view?.loaded && this.wasm && currentTab() !== this.view.tab)
      this.run();
  };

  refresh() { return this.run(m => m.todo_load()); }

  async run(action, adding = false) {
    if (this.busy) return;
    this.busy = true;
    try {
      if (!this.wasm) {
        if (!WebAssembly.Suspending || !WebAssembly.promising) {
          this.failure = 'This page needs a browser with WebAssembly JSPI support.';
          return;
        }
        this.wasm = await load('/TodoMvc.wasm', { http });
        this.limit = await this.wasm.todo_limit();
      }
      this.failure = '';
      const revealNew = adding && currentTab() === 2;
      const saved = await action?.(this.wasm);
      if (revealNew && saved && currentTab() === 2) location.hash = routes[0];
      const next = await readView(this.wasm);
      const update = () => {
        // An unrelated write can change the row number of the same task.
        if (next.edit === -1) this.draft = null;
        this.view = next;
        if (adding && saved) this.querySelector('.new-todo').value = '';
        return this.updateComplete;
      };
      // Animate the DOM change only. A network error leaves the last
      // confirmed view and the user's draft in place.
      if (!this.view?.loaded || next.error ||
          (saved === 0 && next.edit === this.view.edit) ||
          Math.max(this.view.counts[0], next.counts[0]) > 100 ||
          !document.startViewTransition || matchMedia('(prefers-reduced-motion: reduce)').matches) {
        await update();
      } else {
        const transition = document.startViewTransition(update);
        transition.ready.catch(() => {});
        await transition.updateCallbackDone;
      }
    } catch (error) {
      // A trapped module cannot be resumed. Refresh creates a new one.
      console.error(error);
      this.wasm = null;
      this.failure = 'Could not open your list. Check the server and refresh.';
    } finally {
      this.busy = false;
      // Back/forward may have changed the filter during Fetch or capture.
      this.followHash();
    }
  }

  change(text, row) {
    return this.run(async m => {
      const start = await m.todo_title();
      const buffer = new Uint16Array(m.memory.buffer, start, this.limit);
      for (let i = 0; i < Math.min(text.length, this.limit); i++)
        buffer[i] = text.charCodeAt(i);
      return m.todo_change(text.length, row);
    }, row === -1);
  }

  // Keep focus until click/change so blur cannot disable the control
  // between pointerdown and activation. Keyboard navigation still blurs.
  keepEditorFocus(event) {
    if (event.target.closest('button, label, .toggle') && this.querySelector('.edit:focus'))
      event.preventDefault();
  }

  async afterEdit(task, action) {
    if (this.busy) return;
    const editor = this.querySelector('.edit:focus');
    if (editor) {
      const current = this.view.visible.find(item => item.row === this.view.edit);
      await this.finish(current, editor);
      if (this.failure || this.view.edit !== -1) return;
      // An empty edit may have deleted a row and shifted the target.
      if (task) {
        const target = this.view.visible.find(item => item.id === task.id);
        if (target) return action(target);
        return;
      }
    }
    return action(task);
  }

  toggle(task, checked) {
    return this.afterEdit(task, target =>
      this.run(m => m.todo_toggle(target?.row ?? -1, Number(checked))));
  }

  add(event) {
    event.preventDefault();
    return this.afterEdit(null, async () => {
      const input = this.querySelector('.new-todo');
      await this.change(input.value, -1);
      input.focus();
    });
  }

  async begin(task) {
    await this.run(m => {
      this.draft = null;
      return m.todo_begin(task.row);
    });
    if (this.view.edit === task.row) this.querySelector('.edit')?.select();
  }

  cancelEdit() { this.run(m => m.todo_cancel()); }

  finish(task, input) {
    if (this.view.edit !== task.row) return;
    // Textareas expose CR and CRLF as LF. Give WASM the exact original
    // title when the editor still shows the same text.
    const unchanged = input.value === task.title.replace(/\r\n?/g, '\n');
    return this.change(unchanged ? task.title : input.value, task.row);
  }

  row(task) {
    const editing = this.view.edit === task.row;
    return html`
      <li class=${task.done ? 'completed' : ''}
          style="view-transition-name: task-${task.id}">
        <input type="checkbox" class="toggle" aria-label=${'Complete ' + task.title}
          .checked=${live(task.done)} ?disabled=${this.busy}
          @change=${e => this.toggle(task, e.target.checked)}>
        ${editing ? html`
          <textarea rows="1" class="edit" aria-label="Edit task" maxlength=${this.limit}
            .value=${this.draft?.id === task.id ? this.draft.text : task.title}
            ?readonly=${this.busy}
            @input=${e => { this.draft = {id: task.id, text: e.target.value}; }}
            @blur=${e => {
              if (!e.relatedTarget?.classList?.contains('refresh')) this.finish(task, e.target);
            }}
            @keydown=${e => {
              if (e.isComposing) return;
              if (e.key === 'Escape') this.cancelEdit();
              if (e.key === 'Enter' && !e.shiftKey) {
                e.preventDefault();
                this.finish(task, e.target);
              }
            }}></textarea>` : html`
          <span class="title" @dblclick=${() => this.begin(task)}>${task.title}</span>
          <button class="icon rename" aria-label=${'Edit ' + task.title}
            @click=${() => this.afterEdit(task, target => this.begin(target))}>
            <svg viewBox="0 0 24 24"><path d="m4 16 12-12q1-1 2 0l2 2q1 1 0 2L8 20l-5 1zM14 6l4 4"/></svg>
          </button>
          <button class="icon destroy" aria-label=${'Delete ' + task.title}
            ?disabled=${this.busy} @click=${() => this.afterEdit(task, target => this.run(m => m.todo_delete(target.row)))}>
            <svg viewBox="0 0 24 24"><path d="m6 6 12 12M6 18 18 6"/></svg>
          </button>`}
      </li>`;
  }

  render() {
    const error = this.failure || this.view?.error;
    // Keep pointer activation from blurring the editor before Refresh.
    // The blur handler also recognizes keyboard focus on the button.
    const alert = error ? html`<p role="alert">${error}
      <button class="refresh" @pointerdown=${e => e.preventDefault()}
        @click=${() => this.refresh()}>Refresh</button></p>` : nothing;
    if (!this.view?.loaded || this.failure) return error ? alert : html`<p role="status">Opening your list…</p>`;
    const { visible, counts, tab } = this.view;
    const [total, active, done] = counts;
    return html`
      <section class="sheet" aria-label="Todo list" @pointerdown=${this.keepEditorFocus}>
        <form @submit=${this.add}>
          <input class="new-todo" aria-label="New task" placeholder="What needs to be done?"
            maxlength=${this.limit} ?readonly=${this.busy} autocomplete="off">
          <button class="add" ?disabled=${this.busy}>
            <svg viewBox="0 0 24 24"><path d="M12 4v16M4 12h16"/></svg>Add
          </button>
        </form>
        ${alert}
        <nav aria-label="Filter tasks">
          ${tabs.map((name, i) => html`
            <a href=${routes[i]} aria-current=${i === tab ? 'page' : nothing}>
              ${name} <small>${counts[i]}</small>
              ${i === tab ? html`<span class="indicator"></span>` : nothing}
            </a>`)}
        </nav>
        ${visible.length ? html`
          <ul>${repeat(visible, task => task.id, task => this.row(task))}</ul>`
          : html`<div class="empty">
            <svg viewBox="0 0 68 56" aria-hidden="true">
              <circle cx="34" cy="28" r="21" fill="#ddf2e6" stroke="none"/>
              <path d="m23 28 7 7 15-16M7 13 3 10M5 24H1M58 40l5 4m-2-14h5"/>
            </svg>
            <strong>${tab === 2 ? 'No completed tasks yet' :
              total ? 'All caught up!' : 'A clean slate'}</strong>
            ${!total && !tab ? 'Add your first task above.' : ''}
          </div>`}
        ${total ? html`
          <footer>
            <label><input type="checkbox" class="toggle-all"
              .checked=${live(!active)} .indeterminate=${live(!!active && !!done)}
              ?disabled=${this.busy}
              @change=${e => this.toggle(null, e.target.checked)}>
              ${active ? 'Complete all' : 'Uncheck all'}</label>
            <span aria-live="polite">${active} ${active === 1 ? 'item' : 'items'} left</span>
            <button class="clear" ?disabled=${!done || this.busy}
              @click=${() => this.afterEdit(null, () => this.run(m => m.todo_clear()))}>Clear completed</button>
          </footer>` : nothing}
      </section>
      ${total ? html`<p class="hint">Double-click a task to edit it</p>` : nothing}`;
  }
}
customElements.define('todo-list', TodoList);
