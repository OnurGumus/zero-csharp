// The Kanban board's view: two Lit components. <kanban-board> keeps what the
// C# module last said the board looks like and draws it; every change the
// user makes goes to the module (board.js), and what comes back is drawn
// again. <kanban-card> is one card: it only reports what the user did with
// it, as events.

import { LitElement, html, unsafeCSS } from 'https://cdn.jsdelivr.net/gh/lit/dist@3.3.3/core/lit-core.min.js';
import { openBoard } from './board.js';

const headings = { todo: 'To do', doing: 'Doing', done: 'Done' };

// The components' styles, in files of their own: the page prerendered by
// prerender/Prerender.cs puts the same files in its shadow roots.
const [boardStyles, cardStyles] = await Promise.all(['kanban-board.css', 'kanban-card.css']
  .map(async file => unsafeCSS(await (await fetch(new URL(file, import.meta.url))).text())));

// A prerendered page (prerender/Prerender.cs) has each component's shadow
// root already, written in the HTML (declarative shadow DOM). Lit takes
// that root as it is, instead of attaching a new one, which would empty it,
// so the prerendered board stays on screen until there is a board to draw;
// the first real render replaces it.
const keepPrerendered = Base => class extends Base {
  createRenderRoot() {
    // Keep the initial nodes separate from any style nodes Lit installs.
    const initial = this.shadowRoot ? [...this.shadowRoot.childNodes] : [];
    this.shadowRoot?.replaceChildren();
    const root = super.createRenderRoot();
    if (initial.length) {
      this.prerendered = initial;
      root.prepend(...initial);
    }
    return root;
  }
  shouldUpdate(changed) {
    return this.ready() && super.shouldUpdate(changed);
  }
  willUpdate(changed) {
    if (this.prerendered) {
      for (const node of this.prerendered) node.remove();
      this.prerendered = undefined;
    }
    super.willUpdate(changed);
  }
};

class KanbanBoard extends keepPrerendered(LitElement) {
  static properties = { state: { state: true } };
  static styles = boardStyles;

  // Prerendered, it draws nothing until the module has given it a board.
  ready() {
    return !this.broken && (this.state !== undefined || !this.prerendered);
  }

  connectedCallback() {
    super.connectedCallback();
    this.loading ??= this.load();
  }

  async load() {
    try {
      await this.updateComplete;
      this.board = await openBoard(this.getAttribute('src') ?? 'Kanban.wasm');
      await this.show(this.board.snapshot());
    } catch (error) {
      this.failed(error);
    }
  }

  async show(next) {
    if (this.broken) return;
    this.state = next;
    await this.updateComplete;
    await Promise.all([...this.renderRoot.querySelectorAll('kanban-card')].map(c => c.updateComplete));
  }

  failed(error) {
    // A new Lit update can rethrow the previous render failure. Show the
    // alert directly and leave it in place until the page is reloaded.
    this.broken = true;
    console.error('Kanban board', error);
    const alert = document.createElement('p');
    alert.setAttribute('role', 'alert');
    alert.textContent = 'Could not display the board. Reload the page to try again.';
    this.renderRoot.replaceChildren(alert);
  }

  // The one way the board changes: C# does it, Lit draws the result, and a
  // view transition moves each card from where it was to where it is.
  // Returns the new state.
  //
  // The transition is scoped to the columns (element.startViewTransition):
  // the cards' names are in this shadow root, which a transition of the
  // whole document doesn't see. Browsers without scoped transitions show
  // the change at once. The callback waits for the cards too: Lit draws
  // them after the board.
  change(f) {
    const next = f(this.board);
    const show = () => this.show(next);
    const columns = this.renderRoot.querySelector('.columns');
    if (columns?.startViewTransition) {
      const transition = columns.startViewTransition(show);
      transition.ready.catch(() => {}); // A skipped animation still updates the board.
      Promise.all([transition.updateCallbackDone, transition.finished])
        .catch(error => this.failed(error));
    } else {
      show().catch(error => this.failed(error));
    }
    return next;
  }

  render() {
    if (!this.state) return html`<p>Loading the board…</p>`;
    const { message, board } = this.state;
    return html`
      <form @submit=${this.add}>
        <input name="title" placeholder="A new card" aria-label="New card's title" autocomplete="off">
        <button>Add</button>
      </form>
      <p class="message" role="status">${message}</p>
      <div class="columns">
        ${board.columns.map((column, c) => html`
          <section class=${column.name} @dragover=${e => e.preventDefault()} @drop=${e => this.drop(e, c)}>
            <h2>${headings[column.name]}
              <span class="count">${column.cards.length}${column.name === 'doing' ? ` of ${board.doingLimit}` : ''}</span>
            </h2>
            ${column.cards.map(card => html`
              <kanban-card .card=${card} .column=${c} style="view-transition-name: card-${card.id}"
                @move=${e => this.change(b => b.move(card.id, e.detail.column, e.detail.position))}
                @rename=${e => this.change(b => b.rename(card.id, e.detail))}
                @remove=${() => this.change(b => b.remove(card.id))}></kanban-card>`)}
          </section>`)}
      </div>`;
  }

  add(e) {
    e.preventDefault();
    const input = e.target.elements.title;
    if (!this.change(b => b.add(input.value)).message) input.value = '';
  }

  // A card dropped on a column goes below the cards whose middle is above
  // the pointer (not counting itself, which leaves its place first).
  drop(e, column) {
    e.preventDefault();
    const id = Number(e.dataTransfer.getData('text/plain'));
    const position = [...e.currentTarget.querySelectorAll('kanban-card')]
      .filter(c => c.card.id !== id)
      .filter(c => { const r = c.getBoundingClientRect(); return r.top + r.height / 2 < e.clientY; })
      .length;
    this.change(b => b.move(id, column, position));
  }

}

class KanbanCard extends keepPrerendered(LitElement) {
  static properties = { card: { attribute: false }, column: { type: Number }, editing: { state: true } };
  static styles = cardStyles;

  // A prerendered card has no card until the board draws it.
  ready() {
    return this.card !== undefined;
  }

  render() {
    const { id, title } = this.card;
    return html`
      <article draggable="true" @dragstart=${e => e.dataTransfer.setData('text/plain', String(id))}>
        ${this.editing
          ? html`<input .value=${title} aria-label="Card's title" @keydown=${this.key} @blur=${this.save}>`
          : html`<span class="title" title="Double-click to rename" @dblclick=${() => { this.cancelled = false; this.editing = true; }}>${title}</span>`}
        <span class="actions">
          <button aria-label="Move left" ?disabled=${this.column === 0}
            @click=${() => this.send('move', { column: this.column - 1, position: 1e9 })}>‹</button>
          <button aria-label="Move right" ?disabled=${this.column === 2}
            @click=${() => this.send('move', { column: this.column + 1, position: 1e9 })}>›</button>
          <button aria-label="Remove" @click=${() => this.send('remove')}>×</button>
        </span>
      </article>`;
  }

  // Lit reuses a column's card elements when the cards change: an element
  // given another card drops the edit of the one it had (the input's blur,
  // when it goes, must not rename the new card).
  willUpdate(changed) {
    super.willUpdate(changed);
    const old = changed.get('card');
    if (this.editing && old && old.id !== this.card.id) {
      this.cancelled = true;
      this.editing = false;
    }
  }

  updated() {
    if (this.editing) this.renderRoot.querySelector('input')?.focus();
  }

  key(e) {
    if (e.key === 'Escape') this.cancelled = true;
    if (e.key === 'Enter' || e.key === 'Escape') e.target.blur();
  }

  save(e) {
    this.editing = false;
    if (!this.cancelled && e.target.value !== this.card.title) this.send('rename', e.target.value);
    this.cancelled = false;
  }

  send(type, detail) {
    this.dispatchEvent(new CustomEvent(type, { detail }));
  }

}

customElements.define('kanban-board', KanbanBoard);
customElements.define('kanban-card', KanbanCard);
