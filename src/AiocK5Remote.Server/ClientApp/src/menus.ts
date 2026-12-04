// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

/**
 * The top-bar pull-down menus: disclosure buttons (.menu-button with aria-expanded and aria-controls) inside a .menu
 * wrapper, each with a .menu-panel. One menu is open at a time. A menu closes on a second click of its button, on
 * opening another one, on a pointer press outside every menu, on close() (for example a tab switch) and on Escape
 * while focus is inside it; that Escape is consumed so it never reaches the radio's EXIT shortcut. An Escape with
 * every menu closed keeps its normal meaning.
 */
export class MenuBar {
  private readonly buttons = new Map<string, HTMLButtonElement>();
  private openId: string | null = null;

  constructor(private readonly root: HTMLElement) {
    for (const button of root.querySelectorAll<HTMLButtonElement>('.menu-button[aria-controls]')) {
      const panelId = button.getAttribute('aria-controls') ?? '';
      if (panelId === '' || document.getElementById(panelId) === null) {
        continue;
      }
      this.buttons.set(panelId, button);
      button.setAttribute('aria-expanded', 'false');
      button.addEventListener('click', () => this.toggle(panelId));
      button.closest<HTMLElement>('.menu')?.addEventListener('keydown', (event) => {
        if (event.key !== 'Escape' || this.openId !== panelId) {
          return;
        }
        event.preventDefault();
        event.stopPropagation();
        this.close();
        button.focus();
      });
    }
    document.addEventListener('pointerdown', (event) => {
      if (this.openId === null) {
        return;
      }
      const target = event.target;
      if (target instanceof Element && this.root.contains(target) && target.closest('.menu') !== null) {
        return;
      }
      this.close();
    });
    window.addEventListener('resize', () => this.refit());
  }

  /** The id of the open menu panel, or null. */
  get openPanel(): string | null {
    return this.openId;
  }

  /**
   * Open a menu (closing any other) and optionally move focus into it.
   * @param panelId The id of the menu panel.
   * @param focus The element to focus once the panel is shown.
   */
  open(panelId: string, focus?: HTMLElement): void {
    const button = this.buttons.get(panelId);
    const panel = document.getElementById(panelId);
    if (button === undefined || panel === null) {
      return;
    }
    if (this.openId !== panelId) {
      this.close();
      panel.hidden = false;
      button.setAttribute('aria-expanded', 'true');
      this.openId = panelId;
      MenuBar.keepInViewport(panel);
    }
    focus?.focus();
  }

  /** Re-fit the open panel after the window size changed. */
  refit(): void {
    const panel = this.openId === null ? null : document.getElementById(this.openId);
    if (panel !== null) {
      MenuBar.keepInViewport(panel);
    }
  }

  /**
   * Shift a panel left so it stays inside the window (a menu near the right edge, or any menu on a phone). The panel
   * is at most the window width minus a margin (CSS), so a shift is always enough.
   */
  private static keepInViewport(panel: HTMLElement): void {
    const margin = 8;
    panel.style.removeProperty('left');
    panel.style.removeProperty('right');
    const rect = panel.getBoundingClientRect();
    const width = document.documentElement.clientWidth;
    let shift = 0;
    if (rect.right > width - margin) {
      shift = rect.right - (width - margin);
    }
    if (rect.left - shift < margin) {
      shift = rect.left - margin;
    }
    if (shift !== 0) {
      panel.style.left = `${panel.offsetLeft - shift}px`;
      panel.style.right = 'auto';
    }
  }

  /** Close every menu. */
  close(): void {
    for (const [panelId, button] of this.buttons) {
      const panel = document.getElementById(panelId);
      if (panel !== null) {
        panel.hidden = true;
      }
      button.setAttribute('aria-expanded', 'false');
    }
    this.openId = null;
  }

  /** Open a closed menu or close an open one. */
  toggle(panelId: string): void {
    if (this.openId === panelId) {
      this.close();
    } else {
      this.open(panelId);
    }
  }
}
