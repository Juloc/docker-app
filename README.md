# Docker

Docker is a small self-hosted list of things to remember, for you and the people you invite: on your phone or in any browser.

## What it does

- **Write it down in seconds.** A thing to remember has a title and a note; the list shows the newest first.
- **Find it again.** Open any entry for its details, change it or delete it.
- **Share the app safely.** You invite people by a link; everyone signs in with a password and an authenticator app.
- **Use it like an app.** Install it on the home screen of your phone; it follows your light or dark setting and speaks German and English.

## Install

You need Docker with Compose. In the folder of this repository:

```bash
docker compose up -d --build
```

```bash
docker compose logs app
```

Open `http://localhost:8080`. At the first start the setup asks for the setup code from the log, then creates the first account
(password, authenticator app, recovery codes). There is nothing to configure in files: the settings live in the app.

For anything but this machine, put a reverse proxy with HTTPS in front and set its address in the app (Settings, Installation, trusted proxies).

**Update:** get the new version of the repository and run `docker compose up -d --build` again; the database is brought up to date at the start.

**Backup:** everything worth keeping is in two volumes, `db` (the database) and `data` (the server's key file). Back up both.

## More

- Working on Docker: [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)
- What changed in each version: [CHANGELOG.md](CHANGELOG.md)
- The rules of the app family: [base/RULES.md](base/RULES.md)
