# CloudView Security Model

- Access passwords are never stored in plaintext; strong password hashing is enforced.
- Short-lived session tokens authorize remote viewing.
- Remote input is strictly restricted to cursor movement only; keyboard, clicks, scrolling, clipboard, and file transfer are rejected at both browser and host.
