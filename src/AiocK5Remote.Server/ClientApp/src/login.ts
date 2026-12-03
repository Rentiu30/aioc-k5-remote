// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

// The login page. This module is served anonymously, so it must not import other modules (they need a session).

const form = document.getElementById('login-form') as HTMLFormElement;
const username = document.getElementById('username') as HTMLInputElement;
const password = document.getElementById('password') as HTMLInputElement;
const submit = document.getElementById('login-submit') as HTMLButtonElement;
const error = document.getElementById('login-error') as HTMLElement;

function messageFor(status: number): string {
  switch (status) {
    case 401:
      return 'Wrong user name or password.';
    case 429:
      return 'Too many login attempts. Wait a minute and try again.';
    default:
      return `Login failed (HTTP ${status}).`;
  }
}

async function logIn(): Promise<void> {
  error.textContent = '';
  if (username.value.trim() === '' || password.value === '') {
    error.textContent = 'Enter the user name and the password.';
    return;
  }

  submit.disabled = true;
  try {
    const response = await fetch('/api/login', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      credentials: 'same-origin',
      body: JSON.stringify({ username: username.value.trim(), password: password.value }),
    });
    if (response.ok) {
      location.href = '/';
      return;
    }
    password.value = '';
    error.textContent = messageFor(response.status);
  } catch {
    error.textContent = 'The server cannot be reached.';
  } finally {
    submit.disabled = false;
  }
}

form.addEventListener('submit', (event) => {
  event.preventDefault();
  void logIn();
});
