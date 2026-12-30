# S-AITeamwork user guide

[Overview](../README.md) · [Tiếng Việt](HUONG-DAN.md)

A Windows app that hands work to Claude, ChatGPT (Codex) and Google Antigravity. The AIs work directly in a folder on your PC.

**Contents**

- [Install and open the app](#install-and-open-the-app)
- [Get started](#get-started)
- [Three modes](#three-modes)
- [When an AI runs out of quota](#when-an-ai-runs-out-of-quota)
- [Send messages while AI is working](#send-messages-while-ai-is-working)
- [What AI may do in the project folder](#what-ai-may-do-in-the-project-folder)
- [Team mode](#team-mode)
- [Button colors and column widths](#button-colors-and-column-widths)
- [Queue](#queue)
- [Quota](#quota)
- [Backup and undo](#backup-and-undo)
- [Settings](#settings)
- [Troubleshooting](#troubleshooting)
- [Data and privacy](#data-and-privacy)
- [Antivirus software](#antivirus-software)
- [What has been tried with real AI](#what-has-been-tried-with-real-ai)
- [Version history](#version-history)
- [Build it yourself](#build-it-yourself)

## Install and open the app

- **Install:** download `S-AITeamwork-Setup-<version>.exe` from [Releases](../../../releases/latest) (about 181 MB) and run it. Then open the app from the Start menu or the desktop shortcut. You don't need administrator rights, and you can choose the install folder.
- **One installer for everything:** the installer has a separate checkbox for **Claude**, **ChatGPT** and **Antigravity**, all selected at first. Clear the ones you don't need. Tools already on your PC are skipped. **ChatGPT is included in the installer**, so nothing is downloaded for it (it takes about 600 MB once installed). The official Claude and Antigravity builds are downloaded during setup (internet required, several hundred MB each), because Google does not allow redistribution and Claude has its own terms. The installer remembers your choices for the next upgrade. After setup, all that is left is signing in. If you cancel or lose the connection, the app is still installed and you can add the tools later from inside it.
- **Upgrade from inside the app** (version 1.19.0 and later): when a new version is out, a notice appears at the bottom of the left column. See [Update the app](#update-the-app).
- **Upgrade by hand:** run the new installer. There is no need to remove the old version. If the app is open, the installer asks you to close it first. If you have version 1.18.0 or older, you need to do this once.
- **Uninstall:** open **Windows Settings > Apps** and choose S-AITeamwork. Your projects, chats and backups are kept.
- **Use without installing:** if you [build it yourself](#build-it-yourself), double-click `publish\S-AITeamwork.exe`. You can copy this single file anywhere.
- You don't need to install .NET, because the `.exe` contains everything it needs (about 150 MB). Windows 10 version 1809 or later, 64-bit, is required.
- To look around without calling any AI after building, double-click `Chay gia lap.cmd` (simulation). The **Choose a scenario** button in the top corner lets you try various error cases.

## Get started

1. **Install the AI tools**, if the installer has not done it already. You need at least one of the three. On a card that is not installed, click **Install**: the app asks Windows winget to download the official build, and Windows may ask for permission to install supporting libraries. While downloading, the card shows the number of MB reported by winget; if winget reports nothing, it only says that it is downloading. You can click **Cancel** during the download. The button is locked while files are being copied, so that no half-finished installation is left behind. To install a tool yourself, click **Guide**, install it from the provider's page, then click **Refresh**.

   **PCs without winget:** the app and the installer try these steps in order. First, they try to re-enable the winget that comes with Windows. If that fails, they open Microsoft Store so you can install App Installer, and continue by themselves once winget is available. If the PC has no Store (such as Windows LTSC), they show you the provider's official install command and run it in a visible PowerShell window only if you agree. To stop that command, close its window.

   **Broken or unfinished installation:** the card shows a **Reinstall** button, which downloads a fresh build and installs over the old one. **Retry** only checks again and downloads nothing. A file you picked yourself in **Settings** cannot be reinstalled; choose another file instead.

   **Update available:** when the app opens or you click **Refresh**, the card tells you if winget has a newer version than the one in use. It is downloaded only after you click **Update** and agree; the app never updates tools by itself. If an AI is running, or the tool is open in another window, the update has to wait. This notice covers tools installed with winget (including through **Install** and the installer) and the ChatGPT build that comes with the installer. Tools installed in other ways update themselves or follow their own method.
2. **Sign in.** Click **Sign in** on the card, sign in in your browser, then come back. The app notices it automatically and never asks for your password. If you have no project yet, the **Connect your AI accounts** page is shown in the middle. Click **User guide** at the bottom of that page to open this guide.

   ![Connect your AI accounts page](images/sign-in-en.png)

3. **Choose a folder.** Click **+ New project** or **Open an existing folder**, or drag a folder into the left column.
4. **Type a request** and press Enter. Use Shift+Enter for a new line.
5. **Attach files** if needed: drop one or more files anywhere in the chat area, paste an image, or click **Attach**. Each file can be up to 25 MB and must be a type the selected AI can read. Folders are not accepted.

## Three modes

- **Fast**: one AI edits files right away. Good for small jobs.
- **Full**: makes a plan, waits for you to click **Continue**, writes code and creates images at the same time, reviews, then fixes issues. No file is changed before you approve. Each request usually takes 4 to 8 AI calls.
- **Team**: several AIs build one product together. See [Team mode](#team-mode).

Below the message box, you choose the tool, model and effort separately for each job: writing code, creating images and reviewing. Click a button once to open its panel, and again to close it.

If a step fails, the finished steps are kept. Click **Re-run: ...** or **Recreate missing images**. You can switch tools before clicking.

After each run, the AI offers a few **suggested next messages** just above the message box. Click one to put it in the box, edit it as you like, then send it. Suggestions are written as part of the answer, so they use no extra calls. You can turn them off in **Settings > General**.

If the review has **minor suggestions**, each one has a checkbox. Select the ones you want and click **Fix selected**: the coding AI fixes only those items in Fast mode, using 1 call. If you select nothing, they are simply kept on record.

## When an AI runs out of quota

All three modes continue unfinished work by themselves when the quota resets. You don't have to click anything. Files the AI has already written are kept, and the AI reads them again before finishing the job.

- **Fast** and **Full**: the progress block shows when work will continue, with a **Don't wait** button. If you would rather not wait, switch to another AI below the message box, then click **Continue** or **Re-run: ...** If several AIs run out together, the app waits for the latest reset time.
- The continued part has its own backup, so you need to click **Undo** twice to discard everything. Team mode still needs only one undo.
- If the quota runs out during planning, the app finishes the plan and then still waits for your approval.
- **Windows notifications** appear when an AI runs out of quota and when continued work is done, if you are in another window or the app is in the tray. Click a notification to open the app.
- You can turn both off in **Settings > AI tools > When an AI runs out of quota**.

The app must be open to continue by itself. Consider turning on **Start with Windows** and **Close button keeps the app running in the tray** in **Settings > General**.

## Send messages while AI is working

You don't have to wait for the AI to finish. Choose what happens in **Settings > General > When you send a message while AI is working**:

- **Wait** (default): finish the current work first, then handle the new message. If you send several messages, they are combined into one. If you change your mind, click **Redirect now**.
- **Redirect**: the app stops the AI, keeps the files already written, and has the AI continue with your new message. The earlier run is marked **Redirected** and has its own backup, so you need to click **Undo** twice to discard everything.

If you redirect during planning, a new plan is made. If you redirect during coding, the old plan is kept and your new idea is added. Team mode always waits.

## What AI may do in the project folder

The **Access** button below the message box is set separately for each project:

![Access menu](images/access-en.png)

| Level | What AI may do |
|---|---|
| **Edit files only** (default) | Create and edit files in the project folder |
| **Full access** | Also: delete files, run commands, install libraries, run tests |
| **Full access and testing** | Also: open the product, capture its window, click and type to check it |

- The app asks you to confirm when you raise the level, but not when you lower it. The planning, review and image steps never get this access. In Team mode, only the merge and fix steps can test the product.
- **ChatGPT**: commands run in OpenAI's sandbox and can write only in the project folder.
- **Claude**: Anthropic checks each command and blocks dangerous ones, but on Windows there is **no hard barrier** that keeps commands inside the folder. If the project has important data, stay with **Edit files only**.
- **Antigravity**: still edits files only. Google's safe command running needs Windows 11 version 24H2 or later.
- Undo can only restore files in the project folder. It cannot undo what commands did elsewhere.

When testing a product, the AI can open only `.html` pages or `.exe` files inside the project folder, and `localhost` addresses. Web pages open in Microsoft Edge in a separate private window that does not touch your own browser. The AI acts only in that window and cannot use the Windows key, Alt, or paste from the clipboard. Your mouse pointer moves by itself during the test; click **Stop** to interrupt.

## Team mode

The app splits one product into 2 to 5 parts for several AIs. When you start, all of them work at once, each part in its own copy of the project. Then the team lead merges the parts, an AI reviews the result, and issues go back to the AI that made that part.

1. Set **Mode** to **Team**, choose an AI with the **Team lead** button (Claude at High effort by default), then send your request.
2. The team lead reads the project and proposes the assignments. This takes 1 to 2 AI calls. If the request is too small, the team lead recommends another mode, but the decision is yours.

   ![Work assignment table: each row is one part, with its AI on the right](images/team-assign-en.png)

3. Change the AI, model or effort right on each row. A row shows a warning if its AI is not signed in or is running low on quota. Click **+ Backup AI** on a row to choose in advance which AI finishes that part if the main one runs out of quota. Click the **Backup AI** box to change it, or **Remove backup AI** to go without one.

   ![The first part has ChatGPT as the backup AI for Claude](images/team-backup-en.png)

4. The right column shows the **Shared conventions**: the things the parts have in common.
5. Click **Edit assignments** to change names, tasks or files, merge two parts, remove a part, or ask the team lead in your own words to split the work again.
6. Click **Start work**. The progress block shows every part. Click a part's name to see its details, **Stop this part** or **Redo this part**.

The app checks the assignments itself: no file may belong to two parts, paths must be inside the project, and image parts must go to an AI that can create images. If the assignments are wrong, the team lead gets one chance to correct them; if they are still wrong, the run stops.

While the parts are being made:

- All parts run at once and none waits for another. Only merging and reviewing wait for the parts to finish. The parts fit together because of the **Shared conventions**, so read that column before you start.
- Running several AIs at once is faster but also uses quota faster, especially when one AI has several parts.
- When a part is done, its files are copied into the project right away. Files outside its assigned scope are not copied, only listed in the part's details.
- If you edit one of those files while the AI is working, the app does not overwrite it. It asks you to choose **Keep mine**, **Use the AI's** or **View differences**.
- A failed part does not stop the others. Click **Continue the remaining parts** to finish what is left, even after closing and reopening the app.
- **Undo** discards the whole run at once, including parts that were redone.
- The separate copies are in the `team` folder of the app's data location. They are cleaned up when all parts are done or when you send a new request. If the copies would be larger than 1 GB or the disk is almost full, the app asks first.

Merging, reviewing and fixing:

- Before merging, the app runs its own checks, which use no quota: missing or empty files, broken images or wrong image sizes, and references to files that don't exist.
- The team lead only fixes connections and shared files, and does not rewrite parts that are already right. Click the **Merge** step's name to see which files were edited and why.
- If the shared conventions are not enough, the team lead proposes new ones and the app states which parts must be redone. Choose **Agree and redo** (uses more quota) or **Keep the old conventions and merge**.
- The reviewer can only read. The app uses file names to tell which part an issue belongs to and returns it to the AI that made that part. Issues between two parts go to the team lead. For minor suggestions, you choose which ones to fix.
- If issues remain after the number of fix rounds set in Settings, the app lists them, marks the run **Incomplete** and offers **Keep fixing the remaining issues**.
- Unfinished parts prevent automatic merging. Click **Merge finished parts** if you still want to merge; the app first warns you what the product will be missing.
- At the end there is a summary: what each AI did, what the team lead adjusted, which issues were fixed and which remain.

When a step stops partway:

- **With a backup AI**: if the main AI runs out of quota, the backup AI takes over the unfinished files at once, with no waiting. You can set one for each part, the team lead and the reviewer. A part's backup AI also takes over fixes for that part. Each backup AI is used only once per run. If it is not signed in or is also out of quota, the app waits as usual.
- **Continues after a quota reset**: at the reset time, the app has the same AI continue without any click from you. The AI keeps its unfinished files and its earlier session, and does not start over. Other parts keep running in the meantime.
- If the provider does not give a reset time, the app tries again every 30 minutes. Click **Don't wait** to cancel, or turn this off in **Settings > AI tools**. After canceling, you can still ask the app to wait until the reset time and continue.
- Keep the app open; it can be minimized to the tray. If you quit, the schedule is kept: when you open the app again after the reset time, it continues right away. Sending a new request in the same chat, undoing, or clicking **Stop** cancels the schedule.
- **Hand to another AI**: if you don't want to wait, choose an AI, model and effort, then click the hand-over button. The new AI receives the unfinished files and completes them. This works for each part, merging, reviewing and fixing, even while other parts are running. Finished parts are not redone. The app never switches to an AI you have not chosen.

  ![Claude ran out of quota partway, handing the unfinished part to ChatGPT](images/team-hand-en.png)
- **Redo this part**: discards the unfinished work and starts over. Use it when the part went in the wrong direction.
- **If you click Stop, quit the app or lose power** while AI is running, the correct state is there when you reopen the app. Click **Continue the remaining parts** to pick up where it stopped.

## Button colors and column widths

- With the default theme, purple means create, blue means send, open and sign in, red means stop, and orange means undo. Plain outlined buttons are for secondary actions or canceling.
- Drag the divider between columns to change their width. Double-click it to return to the default. The app remembers the widths.

## Queue

Only one request runs at a time. For messages in the same chat, see [Send messages while AI is working](#send-messages-while-ai-is-working). If you send a request in another chat, the app asks whether to **Add to queue** or **Cancel**.

- When the current work is done, queued requests run by themselves in the order you sent them. A plan waiting for approval does not block the queue.
- Each chat holds one queued request. Click **Remove from queue** to put its text back in the message box.
- If the current work is stopped or fails, the queue is **on hold**. The same happens if you quit and reopen the app. Click **Run this request** when you are ready.

## Quota

The bar on each card shows how much is **left**. Below 20% it changes color and says "running low". If the value cannot be read, the card says "Unknown" and shows no bar. Older figures are marked as saved, with the time they were updated.

**Quota used:** each run ends with a line showing the number of calls for each AI and the quota before and after, for example "Claude: 3 calls. Quota 5 hours left 93% → 92%". If you use the same account elsewhere at the same time, that use is included.

**Slow step reminder:** if a Team part runs for 3 minutes or more (5 minutes for steps in other modes) and takes 3 times as long as the others, the app suggests a lighter effort. It only reminds you and never changes it.

To sign out, click **Signed in ▾** on the card. This also signs that command-line tool out for your whole PC.

## Backup and undo

- Before each run, the app backs up the project folder and keeps the 5 latest backups. If the backup fails, no AI is run.
- **Undo** returns the folder to its state before the latest run. Removed files go to the Recycle Bin. You get a separate warning about files you edited yourself afterwards.
- Each re-run has its own backup, so you need several undos to discard everything. Team mode needs only one.
- **Check the size:** open **Settings > Backup** to see the size of each project and backup. Select the backups you don't need and click **Move to Recycle Bin**. After that, you cannot undo that run or the ones before it in the same project. In the Recycle Bin, each backup is a folder with the real file names, holding the files that the remaining backups do not contain.
- `.git`, `node_modules`, `bin`, `obj`, `vendor`, and linked files or folders are **not** backed up. Changes in them are not listed and cannot be undone.

## Settings

- **General**:
  - **Language**: **Tiếng Việt** or **English**. After you change it, the app asks to restart, because the new language applies only after a restart. With English selected, the AIs are also told to answer in English. The installer has both languages too, and the app starts with the one you chose during the first installation.
  - **Start with Windows**, and **Stay in the tray without showing a window** to start quietly. In the tray, the app still checks your accounts and continues unfinished work.
  - **Minimize button hides the app in the tray**, and **Close button keeps the app running in the tray**.
  - Wait or redirect when you send a message while AI is working, suggested next messages, notices about new versions, and the data location.
  - Starting with Windows, minimizing to the tray and running in the background are off by default.
- **Appearance**: choose **Follow Windows**, **Light** or **Dark**, and a color theme: Default, Lavender, Rose, Peach, Sky blue, Buttercream, Mint, or **Custom** with three colors of your own. Click to preview; the change is kept only when you click **Save**. Text and border colors are calculated to stay readable. Stop is always red and Undo is always orange.
- **AI tools**: the path of each tool, the time limit for each step, running without plan approval, the number of fix rounds (0 to 3), continuing after a quota reset, and Windows notifications (the last two are on by default).
- **Backup**: the backup size of each project, and removal of backups you don't need.
- **About**: version, developer, contact, features and system requirements. Click **Check for updates** to ask GitHub right away. Click **Guide** to open this page in your browser, in the app's current language (internet required).

![General tab with the language choice](images/general-en.png)

![Appearance tab](images/appearance-en.png)

![About tab with the Guide button](images/about-en.png)

When the app is in the system tray, click its icon to open it, or right-click and choose **Quit** to close it completely.

## Update the app

![The new version notice at the bottom of the left column](images/update-en.png)

1. Once a day, the app asks GitHub whether there is a new version. If there is one, a notice appears at the bottom of the left column. To check right away, click **Check for updates** in **Settings > About**.
2. Click **Update**. The app shows what is new and the download size (about 190 MB). Nothing is downloaded until you agree.
3. You can keep working during the download, or click **Cancel**. If the connection drops, the app waits and downloads the rest by itself as soon as you are back online. If you close the app during the download, it finishes the next time you open it. If you click **Cancel**, the app stops, and you can click **Resume** to download the rest. The part already downloaded is kept for a week. Only the version you agreed to is downloaded this way; the app asks again for a newer one.

   ![Waiting for the connection, and the Resume button](images/resume-en.png)
4. After the download, the app compares the file's SHA-256 with the one on GitHub. If they don't match, the file is deleted and nothing is installed.
5. The app closes, installs the update and opens again. Your projects, chats and settings are kept. If an AI is working, a window such as Settings is open, the app window is hidden, the download took more than 15 minutes, or it finished only after you reopened the app, the app waits for you to click **Install now** and tells you with a Windows notification.

   If you are busy, choose **Install on exit**: the app downloads the update now but installs it only when you quit, and does not reopen afterwards. To change your mind, click **Install now** or **No, later** in the left column. Minimizing to the tray does not count as quitting. If you shut down Windows without quitting the app, the update is not installed that time, and your choice is kept for the next time you quit.

   ![A new version waiting to be installed on exit](images/exit-en.png)
6. The first time the app opens after an update, it shows a summary of the changes, including versions you skipped. This window appears only once. To read it again, click **What's new** in **Settings > About**. No internet is needed. There you can search for a feature to see which version added it, or type a version number. Click a picture to enlarge it.

   ![Searching for a feature in the history](images/search-en.png)

   ![Summary of changes after an update](images/whats-new-en.png)

- To stop the notices, clear **Tell me when a new version of S-AITeamwork is available** in **Settings > General**. The app then no longer asks GitHub by itself.
- If you use a separate copy of `S-AITeamwork.exe` that was not installed, the app opens the normal installer so you can choose the folder. The old file stays where it is; use the new shortcut from then on.

## Troubleshooting

| Problem | What to do |
|---|---|
| A tool is installed but the card says "Not installed" | Click **Refresh**. If that doesn't help, choose its path in **Settings**. |
| "You must install or update .NET" | You opened a file from an old version, or one in the source code's `bin` folder. Use the installer, or open `publish\S-AITeamwork.exe` if you built the app yourself. |
| Fast or Full: quota ran out partway | Nothing to do, the app continues by itself. To finish sooner, switch tools below the message box, then click **Continue** or **Re-run: ...** |
| No Windows notifications | They appear only when the S-AI Teamwork window is not in front. Also check **Focus assist** and **Notifications** in Windows Settings. |
| Team: a part ran out of quota | Nothing to do, the app continues when quota is available. To finish sooner, click **Hand to another AI**. |
| Team: a part shows **Error** for another reason | Click **Continue the remaining parts** to finish it, **Redo this part** to start it over, or **Hand to another AI**. |
| The scheduled time has passed but work has not continued | Check that the AI's account card says **Signed in** and that nothing else is running. The work continues once both are ready. |
| Team: "No other AI is ready" | Sign in to one more account in the left column. Image parts can only go to an AI that can create images. |
| Team: a part or the merge step says **Waiting for you** | You edited a file while the AI was working. Click the part's name and choose which version to keep. |
| Team: merging or reviewing failed | Click **Merge and review** or **Re-run Review**, or hand that step to another AI. Finished parts are not redone. |
| Full access is on but the AI still doesn't run commands | Check which AI is selected in the **Write code** button. Antigravity only edits files. Claude may also refuse a command that Anthropic considers dangerous. |
| The mouse moves by itself during a product test | The AI is clicking in the product's window. Click **Stop** to interrupt; that window closes by itself. |
| "Folder not found" | Click **Locate** if you renamed or moved the folder. |
| The model list is out of date | Edit `models.json` in the data location (**Settings > Open this folder**), then reopen the app. |
| No new window appears when you open the app | The app opens only one window. Look for the flashing window on the taskbar, or the icon in the system tray. |
| **Update** says it failed | Check your internet connection and click **Resume** (or **Update**), or click **Open download page** to get the installer with your browser. The version you have keeps working. |
| Antivirus warning | See [Antivirus software](#antivirus-software). |

## Data and privacy

- Settings, chats and backups are kept in `D:\AppData\S-AI Teamwork\`. If the PC has no D drive, another hard drive is used, or `C:\Users\<name>\S-AI Teamwork`. You can change this in **Settings**.
- The first time version 1.1 or later opens, old data in `%LOCALAPPDATA%\AITeam` is copied to the new place. The app asks before moving the old copy to the Recycle Bin.
- The data location, the language and the start-with-Windows entry are kept in your own part of the registry (HKCU). Windows still uses its temporary folder to unpack a few Microsoft libraries when the `.exe` opens.
- The app leaves none of its own files in your project folder, does not read sign-in tokens, and sends no statistics.
- To look for a new version, the app only reads the public release page on GitHub and sends none of your data. GitHub still sees your IP address, as with any web page. You can turn this off in **Settings > General**.
- What you type and the files in the project are sent to the AI providers you choose. Don't keep passwords or private keys in the project folder.

## Antivirus software

- The `.exe` is not compressed or obfuscated, needs no administrator rights, and carries its full name and version. AI tools are installed by Microsoft's winget. The only `.exe` the app downloads is its own installer from GitHub, when you click **Update**, and it checks the SHA-256 before running it. This detects a file that was damaged or changed on the way, but it does not replace a code signature. Only when a PC has no winget and you agree does the provider's install command run in PowerShell, and your antivirus may ask about that step.
- The `.exe` and the installer are **not code-signed yet**, so Windows SmartScreen, Avast, BKAV or Kaspersky may warn about them or block them the first time. A code-signing certificate would help the most.
- If you get a false alarm, send the file to the antivirus vendor so they can clear it. Don't turn off your antivirus.

## What has been tried with real AI

Full mode has been run with all three: Claude planned and wrote code, ChatGPT created images, and Antigravity reviewed. Antigravity has also written code in Fast mode.

Team mode has been run for real once (29 Dec 2026) on a small countdown page with 2 parts and no images: Claude assigned the work, Claude and ChatGPT worked in parallel, Claude merged, and Antigravity reviewed. It took 5 AI runs and about 7 minutes. The page worked correctly in a browser, and one Undo removed all the new files.

These features from version 1.13.0 have **not been tried with real AI**: redirecting, suggested messages, full access, AI testing the product itself, fixing minor suggestions, and quota used. The product testing tools have been run for real on a PC with a sample page: opening it, clicking a button, typing Vietnamese text, capturing the window and closing it. Claude Code was able to connect to these tools, and Codex accepted the configuration.

Also not tried with real AI: the fix round after a review, clicking Stop partway, answers in English, and in Team mode creating images, the team lead having to edit files while merging, changing the shared conventions, handing work to another AI, the backup AI, and running 3 or more parts at once. The same goes for continuing after a quota reset in all three modes. These have only been tried in simulation.

The **Install** button and the tool installation step in the installer have only been tried in simulation, although reading the MB count and canceling a download were tried with a real winget package. The steps for PCs without winget have also only been tried in simulation. Checking for new versions of the AI tools was tried with real winget, while the **Update** button on the tool cards has only been tried in simulation.

## Version history

**1.24.1** (30 Dec 2026)
- Fixed: clicking a tool in the picker could select a different one, for example **Review** always went back to Antigravity.

**1.24.0** (29 Dec 2026)
- An update you agreed to finishes downloading by itself when you are back online or reopen the app, with nothing to click. The app waits for the connection as long as it takes, instead of reporting an error after 10 minutes.
- If the download finishes after reopening, or takes more than 15 minutes, the app tells you and waits for you to click **Install now** instead of closing by itself.
- Clicking **Cancel** stops this, and a newer version still needs your approval.

**1.23.0** (29 Dec 2026)
- Update downloads can resume: if the connection drops, the app waits and then downloads only the rest instead of starting over.
- If you click **Cancel**, close the app or stay offline too long, the part already downloaded is kept. Click **Resume** later to continue.
<!-- ảnh: resume-en.png | Waiting for the connection to come back, and the Resume button -->

**1.22.0** (29 Dec 2026)
- A Windows notification when a new version finishes downloading while the window is hidden. The app then waits for you to click **Install now** instead of closing and reopening by itself.
- Click a picture in **What's new** to enlarge it.
- A search box in **What's new**: type a feature, with or without accents, to see which version added it.
<!-- ảnh: search-en.png | Searching for a feature in the What's new window -->

**1.21.0** (29 Dec 2026)
- Added a **What's new** button in **Settings > About** to see the changes in each version again, with no internet needed.
- **Install on exit**: downloads the new version now but installs it only when you quit, without interrupting your work.
- A downloaded installer is kept when you reopen the app, so it is not downloaded again.
- The What's new window shows pictures for the main features.
- Fixed: the reading window opened taller than the screen for long text.
<!-- ảnh: exit-en.png | A new version waiting to be installed on exit, at the bottom of the left column -->

**1.20.0** (29 Dec 2026)
- After an update, the first start shows a summary of the changes, including versions you skipped.
- The reading window now fits the length of its text.

**1.19.0** (29 Dec 2026)
- The app tells you when a new version of S-AITeamwork is on GitHub. Click **Update** and it downloads the installer, checks the file, installs it and opens again.
- Added **Check for updates** in **Settings > About**, and a setting to turn the notices off in **Settings > General**.
<!-- ảnh: update-en.png | The new version notice and the question before updating -->

**1.18.0** (29 Dec 2026)
- Added a **User guide** button on the **Connect your AI accounts** page, so first-time users see it right away.
- The Team mode section of the guide now has screenshots: the assignment table, choosing a backup AI, and handing work to another AI.

**1.17.0** (29 Dec 2026)
- Added a **Guide** button in **Settings > About** that opens the user guide in the app's current language.
- The user guide now has screenshots for signing in, choosing the access level and settings.
- Fixed: when redirecting or running the queue, there was a very brief moment when other work could start at the same time.

**1.16.0** (29 Dec 2026)
- Choose **Tiếng Việt** or **English** in **Settings > General**. The app, its notifications and the installer all support both languages.
- Released as open source under the MIT License, with a bilingual page on GitHub.
<!-- ảnh: general-en.png | Choosing the language in Settings -->

**1.15.0** (29 Dec 2026)
- **Fast** and **Full** modes also continue by themselves when the quota resets, even after closing and reopening the app.
- Windows notifications when an AI runs out of quota and when continued work is done.
- Team: choose a **backup AI** in advance for each part, the team lead and the reviewer.
- Settings: startup and system tray options moved to the top of the General tab, with a new option to stay in the tray when starting with Windows.
- Fixed: when Windows started the app in the tray, work waiting for quota did not continue until you opened the window.
<!-- ảnh: team-backup-en.png | A backup AI in the assignment table -->

**1.14.0** (29 Dec 2026)
- Team: all parts run at once as soon as you click **Start work**; only merging and reviewing come last. Removed the setting for the number of parts running at once.
- When an AI runs out of quota, the app continues its work after the reset, even after closing and reopening. This can be turned off in Settings.
- Unfinished parts are kept: the same AI, or another one you choose, continues from there instead of starting over.
- The final summary states which AI continued which AI's unfinished work.

**1.13.0** (29 Dec 2026)
- Drop files anywhere in the chat area to attach them. The **Attach** button is still there.
- Send messages while AI is working: wait or redirect, chosen in Settings.
- Suggested next messages after each run.
- Access level for each project: **Edit files only**, **Full access**, **Full access and testing**.
- AI can open the product, click and type to test it, when you allow it.
- Shows the number of calls and the quota used after each run.
- Reminds you when a step takes much longer than the others and suggests a lighter effort.
- Choose which of the reviewer's minor suggestions to fix.

**1.12.0** (29 Dec 2026)
- **Team** mode, stage 4: complete handling of interruptions.
- Added **Hand to another AI** for unfinished parts, merging, reviewing or fixing.
- Added the option to wait for the quota reset and then continue.
- The final summary correctly names the AIs that did and fixed the work, even if you switched partway.
- Error reasons are shown in full and no longer cut off.

**1.11.0** (28 Dec 2026)
- **Team** mode, stage 3: automatic checks, merging by the team lead, review, issues returned to the right part, final summary.
- Asks before changing the shared conventions and redoing affected parts.
- Added **Merge finished parts**, with a warning about what the product will be missing.
- Team runs from version 1.10.0 can be opened and continued with **Merge and review** right away.
- The old error line disappears when you continue a Team run.

**1.10.0** (28 Dec 2026)
- **Team** mode, stage 2: AIs work in parallel in separate copies, and only files within their scope are copied into the project.
- View progress, stop or redo each part. The file list shows which AI made each change.
- If you edit a file while AI is working, the app asks which version to keep and does not overwrite it.
- Added a setting for the number of parts running at once. Merging and reviewing were not available yet.

**1.9.0** (28 Dec 2026)
- Added **Team** mode, stage 1: the team lead proposes assignments and shared conventions; you review them, change AIs, edit, or ask for a new split. Parts could not be run yet.

**1.8.0** (28 Dec 2026)
- Choose light, dark or follow Windows in **Settings > Appearance**.

**1.7.0** (28 Dec 2026)
- Choose a color theme in **Settings > Appearance**: 6 pastel palettes, or your own main, button and background colors.

**1.6.0** (28 Dec 2026)
- The installer includes ChatGPT (Codex), so you only need to sign in after setup. It is skipped if the PC already has ChatGPT.

**1.5.0** (28 Dec 2026)
- Tells you when an AI tool installed with winget has a new version, and updates only when you click.

**1.4.0** (28 Dec 2026)
- PCs without winget can install the AI tools too: the app tries to re-enable winget, then Microsoft Store, then the provider's official install command. It always asks before running the provider's command.

**1.3.1** (28 Dec 2026)
- The installer has separate checkboxes for Claude, ChatGPT and Antigravity, and downloads only the tools you choose.

**1.3.0** (28 Dec 2026)
- The installer downloads and installs missing AI tools, leaving only sign-in to do.
- Added the Backup tab in Settings: see the size of each project and choose backups to move to the Recycle Bin.
- Building from source no longer leaves an `.exe` that asks for .NET.

**1.2.3** (28 Dec 2026)
- Added a Reinstall button for AI tools that are broken or only partly installed.
- If a PC has several copies of a tool, broken ones are skipped and a working one is used.

**1.2.2** (28 Dec 2026)
- Shows the MB downloaded while installing AI tools, exactly as winget reports it.
- Fixed in 1.2.1: the card could say the download was complete and lock the Cancel button before anything was downloaded.

**1.2.1** (28 Dec 2026)
- Added a Cancel button for AI tool downloads, and a confirmation if you close the app while installing.

**1.2.0** (28 Dec 2026)
- Added a Vietnamese installer: shortcuts, upgrading over the old version, and uninstalling while keeping your data.

**1.1.0** (28 Dec 2026)
- Data moved to `D:\AppData\S-AI Teamwork\`, which can be changed in Settings.
- Added the About tab.
- Added starting with Windows, minimizing to the system tray, and running in the background after the window is closed.
- Added a one-click install button for each AI tool. The `.exe` runs on PCs without .NET.
- Write code, Create images and Review buttons: click again to close the panel.

**1.0.0**: first version.

## Build it yourself

You need the .NET 10 SDK, and Inno Setup 6 if you want to create the installer (`winget install --id JRSoftware.InnoSetup -e`). Close the app first, then double-click `Xuat ban.cmd`. The script runs the tests, raises the version number, and writes the `.exe` to `publish` and the installer to `bo-cai`. That folder keeps only the 2 newest installers; older ones go to the Recycle Bin.

The installer's source is in the `cai-dat` folder. To include Codex in the installer, or a newer version of it, run `cai-dat\Lay Codex.ps1` (downloads about 200 MB from OpenAI's GitHub and checks the SHA-256 hash and digital signature), then publish again. The downloaded copy is kept in `cai-dat\goi-kem`. Without it, ChatGPT is downloaded during setup like the other two tools.

For a larger feature, raise the middle number (1.2 to 1.3):

```powershell
& '.\Xuat ban.cmd' -Phan minor
```

The source code uses the internal name `AITeam`. Results of checking the CLIs, in Vietnamese: [cli-notes.md](cli-notes.md).
