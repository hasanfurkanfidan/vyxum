# Installing Vyxum

[Türkçe](KURULUM.md)

This guide is for the person who installs Vyxum on a Windows computer. No technical knowledge is needed. The installation takes about 15 minutes.

## 1. What you need

- A computer with Windows 10 or 11, 64-bit. Windows 7, 8 and 8.1 are not supported; on them the setup stops with a message before it installs anything. To see your Windows version, right-click Start and open **System**: the version is under "Windows specifications", and "System type" must say "64-bit operating system".
- An administrator account on that computer. Windows asks for confirmation during the installation.
- The scale, connected with a serial cable or a USB-serial cable, or a scale on the network (its IP address and port).

That is all. Vyxum does not need an internet connection, a database server or any other program. The installation does not download anything.

## 2. Install

1. Double-click the file `VyxumSetup-<version>.exe` that you received.
2. Windows may show the message **"Windows protected your PC"**. This happens because the setup file is not digitally signed yet. It is safe to continue: click **More info**, then **Run anyway**.
3. Windows asks whether the app may make changes to the computer. Click **Yes**.
4. Follow the installer. It normally needs no choices from you. It does the following:
   - copies Vyxum to `C:\Program Files\Vyxum`;
   - installs two Windows services, **Vyxum Web** and **Vyxum Agent**. They start by themselves every time Windows starts;
   - creates a **Vyxum** icon on the desktop and in the Start menu.
5. At the end, if the **Open Vyxum** box is ticked, Vyxum opens. Click **Finish**.

If the installer asks for a language, choose Türkçe or English.

## 3. First start: the setup wizard

The first time Vyxum opens, a setup wizard appears. It has five steps: **Database**, **Scale**, **Company**, **License** and **Products**. Use **Next** to go on and **Back** to return.

The wizard can only be run on the computer where Vyxum is installed.

**Step 1: Database.** The question is "Where should records be stored?" Keep **Store on this computer (recommended)** selected and click **Next**. Nothing else is needed.

Only if your company has a SQL Server, open **Advanced: SQL Server**, enter the connection string that your IT department gives you and click **Test connection**. You can go on only after the test succeeds.

**Step 2: Scale.** Vyxum looks for the scale by itself. Keep the scale switched on and connected. Vyxum tries every serial port with the usual settings. It sends only read commands to the scale. It never changes the scale's settings.

- When the scale is found, put something on the scale. If the weight on the screen changes, click **This is the right scale**.
- If no scale is found, check the cable and the power of the scale, then click **Search again**.
- If it still does not work, click **Set up manually** and enter the settings from the scale's menu. For a network scale, enter its IP address and port.
- You can click **Skip** and add the scale later under Settings, Devices.

**Step 3: Company.** Type the company name and click **Next**. The name appears on the screens and in the reports.

**Step 4: License.** If you have a license file, select **Load a license file**, then use **Choose file** to select the `.vxlic` file. If you do not have one, keep **Continue free** selected. Weighing, Products and Records work without a license. For details, see the [licensing guide](LICENSING.md).

**Step 5: Products.** Add the first products you will weigh, or click **Skip**. You can add products later on the Products screen.

At the end you see **Setup complete**. Click **Go to weighing** to start weighing. The wizard does not open again. Later changes are made on the Settings screen.

## Opening Vyxum from a phone or another computer

By default only the computer where Vyxum is installed can open it (`http://localhost:5000`). To open it from a phone or another PC on the same network, tick **Allow phones and other computers on the local network to open Vyxum** in the setup. It is not ticked by default. An update keeps your earlier choice, and you can run the setup again to change it.

With the box ticked, Vyxum listens on all network addresses and a Windows Firewall rule named "Vyxum" lets only the local network reach port 5000, on domain and private networks (not public ones). Then on the phone or PC open `http://<name or IP address of the Vyxum computer>:5000` in the browser. Find the address with `ipconfig` on that computer.

- **Security:** the free version has no sign-in. Anyone on the network who opens the address can use the weighing screens. Tick the box only on a network you trust (not guest or public Wi-Fi).
- Administration stays on the computer where Vyxum is installed: the setup wizard, backups and restore, the support bundle and updates cannot be used from a phone or another PC.
- Scales and the agent keep using this computer's own address.
- To turn it off, run the setup again with the box cleared. This removes the firewall rule and goes back to this computer only. Uninstalling also removes the rule.
- If you changed the port in `vyxum.json`, also change the firewall rule (the setup creates it for port 5000).

## 4. Daily use

- Double-click the **Vyxum** icon on the desktop. The Vyxum window opens. It has no address bar.
- Press **F11** to switch between full screen and the normal window.
- The Vyxum services run in the background. Leave the computer on during working hours.

When Vyxum starts, it shows "Starting Vyxum…" for a few seconds.

## 5. Settings

Open **Settings** in Vyxum.

- **Devices:** add a new scale with **Add scale**, or change an existing one with **Edit**. You can run a live test there: put something on the scale and check that the weight changes.
- **About:** shows the version, the company, the data folder and the date of the last backup. Backups are managed here too (see below).

### Backups and restore

Vyxum copies your records automatically every night at 02:00 and keeps the newest 14 copies in `C:\ProgramData\Vyxum\backups`. If the computer was switched off at that time, the backup is taken a few minutes after the next start. Vyxum also takes a copy before every update.

In **Settings**, **About**, the **Backups** section shows each copy with its time, the reason and its size, and whether the last automatic backup worked. If it failed, the reason is shown there.

- **Back up now** takes a copy at once.
- **Restore** brings back the records as they were at the time of that copy. **All changes made after that time are lost.** Before restoring, Vyxum takes a copy of the current records (marked "Before a restore"), so you can go back. You must tick "I understand..." before the button works. When it is done, the page reloads.

Taking and restoring a backup is only possible on the computer where Vyxum is installed. On other computers the list is shown, but the buttons are not.

If you use a SQL Server database, Vyxum uses SQL Server's own backup: the copies are written by the SQL Server service, into its default backup folder, and Vyxum keeps a list of them. The SQL Server login of Vyxum needs the right to back up and restore this database. Your database administrator should keep their own backups too.

Optional settings in `vyxum.json` (you normally do not need them):

```json
{ "Vyxum": { "Backup": { "NightlyEnabled": true, "NightlyTime": "02:00", "KeepCount": 14, "SqlServerDirectory": "D:\\SqlBackups" } } }
```

`SqlServerDirectory` is the folder as the SQL Server service sees it; leave it out to use SQL Server's default backup folder. If SQL Server reports none (for example LocalDB), Vyxum uses the folder of the database's data file. If a backup still fails with a folder or permission error, set `SqlServerDirectory` to a folder the SQL Server service account can write.

## 6. Update

Vyxum is not updated from the internet. There are two ways, and both keep your records and settings.

**From Vyxum (Settings > About > Update).** On the computer where Vyxum is installed:

1. Choose the update file (`VyxumUpdate-<version>.vxupdate`) that you received from Vyxum. Vyxum checks that it was really made by Vyxum, that it was not changed, and that it is newer than the installed version. A file that fails any check is refused with the reason. Going back to an older version is not allowed.
2. Check the version, date and size shown, then press **Install update** and confirm. Vyxum closes for a few minutes and everyone using it is disconnected.
3. Vyxum takes a backup first (reason "Before an update"). If the backup fails, the update does not start.
4. The new version is installed and started. About then says "Updated from X to Y".

The update log is written to `C:\ProgramData\Vyxum\logs\update-<date>.log` and is included in the support bundle. The update buttons work only on the computer where Vyxum is installed.

**By the setup file.** Use this if the update does not start, or for the version that adds this feature:

1. Double-click the new `VyxumSetup-<version>.exe` and follow the steps of section 2.
2. The installer finds the installed version and stops the Vyxum services.
3. It makes a backup of the database automatically, in `C:\ProgramData\Vyxum\backups`.
4. It replaces the program files and starts the services again.

Your records and settings are kept. The backups folder keeps the newest 14 backups (see "Backups and restore" below).

## 7. Uninstall

1. Open **Settings**, then **Apps**, then **Installed apps**.
2. Click **Vyxum**, then **Uninstall**.
3. At the end, Vyxum asks: "Do you also want to delete the database, settings and backups?" The default answer is **No**, and your data is kept. Click **Yes** only if you want to delete all records. This cannot be undone.

## 8. Troubleshooting

**The setup says "Vyxum requires Windows 10 or 11, 64-bit".**
- This computer has Windows 7, 8, 8.1 or a 32-bit Windows. Vyxum cannot be installed on it.
- Upgrade the computer to Windows 10 or 11, or install Vyxum on another computer with 64-bit Windows 10 or 11.

**The scale is not found.**
- Check that the scale is switched on and the cable is firmly plugged in at both ends.
- Close other programs that use the same port, for example the scale's own software.
- If you use a USB-serial adapter, install the driver of the adapter first. The adapter maker provides it.
- Click **Search again**, or use **Set up manually**.

**"Starting Vyxum…" stays on the screen.**
- Wait one minute. If Vyxum still does not start, it shows a message. Click **Try again**.
- Restart the computer. This solves the problem in most cases.

**The dealer or support asks for details.**
Make a support bundle and send the file:
1. On the computer where Vyxum is installed, open **Settings**, then **About**.
2. In the **Support bundle** section, click **Create support bundle**. The browser saves a file named `vyxum-support-<date>-<time>.zip` (usually in the Downloads folder).
3. E-mail that file to your dealer or support person.

The bundle holds the version, the settings (passwords, keys and tokens are replaced by `***`), the state of modules, license and devices, the last backups, and recent warnings and errors. It holds no weighing records, no product list and no database. It can only be made on the computer where Vyxum is installed. Vyxum does not send it anywhere; you send it yourself.

**Where are my records and settings?**
All data is in the folder `C:\ProgramData\Vyxum`:
- `vyxum.db`: the records (the database);
- `vyxum.json`: the settings written by the setup. You do not need to edit this file;
- `backups`: the automatic backups.

Only administrators can open this folder, because it holds your records and the database password. Do not delete this folder unless you want to remove all data.

**"Windows protected your PC" appears again.** This is normal until the setup file is digitally signed. See section 2.
