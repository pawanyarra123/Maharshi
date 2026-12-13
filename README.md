# CloudView

Cloud-based remote desktop screen-sharing and cursor-movement application.

## Architecture Overview

CloudView consists of five primary modules:
1. **Windows Host Agent** (`windows-agent/`): C# / .NET Worker Service + Interactive Capture Agent (Windows Graphics Capture / DXGI, H.264, WebRTC, movement-only cursor control).
2. **Cloud Backend & Device Management** (`backend/`): Python + FastAPI + PostgreSQL + WebSocket signalling, deployed on Railway.
3. **Real-Time Streaming Engine**: WebRTC with STUN/TURN traversal.
4. **React Browser Dashboard** (`frontend/`): React + TypeScript + Vite viewer for Google Chrome.
5. **Security, Monitoring & Session Control**: Strong password hashing, short-lived session tokens, device revocation, audit logging, and strict input restriction (cursor movement only).

## Repository Structure

```
CLOUDVIEW/
├── backend/          # Python FastAPI backend & PostgreSQL models
├── windows-agent/    # C# .NET Windows Service, Capture Agent & Installer
├── frontend/         # React + TypeScript + Vite browser dashboard
├── infrastructure/   # Docker, database & deployment configs
├── docs/             # Architecture, API, security & installation docs
└── README.md
```

## Quick Start (Backend)

```bash
cd backend
python -m venv .venv
.venv\Scripts\activate
pip install -r requirements.txt
uvicorn app.main:app --reload
```
