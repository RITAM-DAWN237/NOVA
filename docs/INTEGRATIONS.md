# Connecting accounts

Nothing is connected until you do it. Each item below needs something only you can do. Open Settings by typing "settings" into NOVA.

Commands below use `<NOVA>` for the folder NOVA is in. For an installed copy that is `%LOCALAPPDATA%\Programs\NOVA`, with its programs in `app`; for a copy built from source it is the project folder, with its programs in `dist\app`.

## An online AI

Settings, AI. Choose a service, press "Get a key", paste the key and press Enter. NOVA checks it and suggests a model. OpenAI and Anthropic charge your account by use, and NOVA can't see the amount; set a limit on their site. Settings, AI also has a daily limit on the number of requests.

## Gemini, for the natural voice (about 2 minutes)

1. Go to https://aistudio.google.com/apikey and create a key in a project **without billing**. That is what keeps it free.
2. In Settings, AI (or on the Start page), paste it next to Gemini.

On the free plan Google may use what you say to improve its products. If you don't want that, leave the key out; NOVA then uses the voice on this PC.

## Google: Gmail, Calendar, Drive, Sheets, YouTube (about 10 minutes, once)

Google requires your own app registration for this.

1. Open https://console.cloud.google.com, create a project called NOVA. Do not add billing.
2. APIs and Services, Library: enable Gmail API, Google Calendar API, Google Drive API, Google Sheets API, YouTube Data API v3.
3. Google Auth Platform, Branding: fill in the app name and your email. Audience: External. Add yourself as a test user.
4. Clients, Create client, Desktop app. Copy the client ID and secret into Settings, Connections.
5. Press Sign in. Google warns that the app isn't verified; it is yours, so continue.

While the app stays in "Testing", Google ends the sign-in after 7 days. Choosing "In production" avoids that; for your own use it does not need Google's review, but the warning page stays.

| Account | NOVA may | NOVA can't |
|---|---|---|
| Gmail | read mail, recognise sponsorships and deadlines; write drafts if you turn that on | send, delete, or change mail |
| Calendar | read events and plan around them | change events |
| Drive | find files by name | read the contents |
| Sheets | keep one sponsorship sheet that it created; off until you turn it on | see your other sheets |
| YouTube | read your channel's public figures and uploads | upload, edit or comment |

## GitHub (1 minute)

https://github.com/settings/personal-access-tokens, new fine-grained token, public repositories read-only. Paste it in Settings. Shows issues and pull requests assigned to you.

## Your phone (about 15 minutes, once)

You need a free Cloudflare account and [Node.js](https://nodejs.org). In a terminal:

```powershell
cd <NOVA>\cloud
npx wrangler login
npx wrangler d1 create nova
```

Copy the `database_id` it prints into `<NOVA>\cloud\wrangler.toml`, then:

```powershell
npx wrangler d1 execute nova --remote --file schema.sql
npx wrangler deploy
```

Put the address it prints into Settings, Connections, Phone. NOVA shows two values and a QR code:

```powershell
npx wrangler secret put PC_HASH
npx wrangler secret put PHONE_HASH
```

Scan the code with the phone's camera, then use "Add to Home screen". The code is the key, so don't show it on stream.

## Other AI assistants

| Service | Bringing earlier conversations in | While you chat |
|---|---|---|
| ChatGPT | Settings, Data controls, Export. Then `nova-cli import <file>` | not possible |
| Claude | Settings, Privacy, Export. Same import | through MCP, see below |
| Gemini | Google Takeout, My Activity, Gemini Apps, JSON | not possible |
| Any of them | the "Save to NOVA" browser button, one page at a time | no |

**MCP** lets Claude Desktop or Claude Code read your plan and memory and add tasks. Turn on "Let them use NOVA" in Settings, Connections, then:

```powershell
claude mcp add nova -- <NOVA>\app\nova-cli.exe mcp
```

**Browser button (prototype):** in Chrome open `chrome://extensions`, turn on Developer mode, Load unpacked, choose `<NOVA>\extension`. It saves the page you're on to Downloads\NOVA, only when you press it. Tested on imitation pages, not yet on the real sites.

## Not available

- **vidIQ**: no sign-in exists that NOVA could use. Shown as "Not available".
- **YouTube Studio**: private analytics (revenue, retention) aren't read. Shown as "Limited".
- **Instagram, WhatsApp, Discord, Notion**: not built.
