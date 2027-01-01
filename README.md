<p align="center"><img src="docs/pictures/head.webp" alt="Docker: everything that runs on your server, on one calm page"></p>

<p align="center">
  <a href="https://github.com/Juloc/docker-app/releases"><img src="https://img.shields.io/github/v/release/Juloc/docker-app?include_prereleases&display_name=release&label=release&color=3b75c7" alt="Newest release"></a>
  <img src="https://img.shields.io/badge/.NET-10-512bd4?logo=dotnet&logoColor=white" alt=".NET 10">
  <img src="https://img.shields.io/badge/PostgreSQL-18-4169e1?logo=postgresql&logoColor=white" alt="PostgreSQL 18">
  <img src="https://img.shields.io/badge/Docker-ready-2496ed?logo=docker&logoColor=white" alt="Runs in Docker">
  <a href="https://github.com/Juloc/JulOS"><img src="https://img.shields.io/badge/part_of-JulOS-8b6fe0" alt="Part of JulOS"></a>
</p>

<p align="center">
  <a href="#install-it">Install</a> ·
  <a href="https://github.com/Juloc/docker-app/releases">What is new</a> ·
  <a href="https://github.com/Juloc/JulOS">JulOS</a> ·
  <a href="https://github.com/Juloc/docker-app/issues">Something is wrong?</a>
</p>

## Is everything fine?

One look is enough. What needs you stands out.

![All stacks with their state, load and new versions](docs/pictures/stacks.webp)

## Updates without the sweat

It makes a copy first and watches the new version. If it does not start well, the old one comes back.

![The updates that are ready, with the old and the new version](docs/pictures/updates.webp)

## Look inside

Logs as they happen, a terminal, load and disk, for every container.

![The logs of two containers together](docs/pictures/logs.webp)

## Every night a backup, and every week a test that it really works

<img src="docs/pictures/backup-phone.webp" width="49%" alt="The machine backup on a phone"> <img src="docs/pictures/backup-phone-dark.webp" width="49%" alt="The machine backup on a phone in the dark">

## At home in JulOS

<a href="https://github.com/Juloc/JulOS"><img src="docs/pictures/julos.webp" alt="Part of JulOS: your own desk in the browser, one sign-in for all your apps"></a>

Docker opens in a window on your JulOS desk, next to your mail, your files and everything else. You sign in once. It also runs fine on its own.

## Install it

All you need is Docker and one file:

```bash
curl -O https://raw.githubusercontent.com/Juloc/docker-app/main/docker-compose.yml
docker compose up -d
docker compose logs app
```

Open `http://localhost:8080` and type in the setup code from the last command.

To update, run `docker compose pull` and then `docker compose up -d` again.

Rights, protected stacks, a reverse proxy and backups: [docs/INSTALL.md](docs/INSTALL.md).
