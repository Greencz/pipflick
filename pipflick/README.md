# Running PipFlick next to Jellyfin

PipFlick gets its own container, its own port and its own **copy** of the settings. Jellyfin keeps running until you switch it off yourself, and going back means starting it again.

Needed: about 3 GB free for the image, and as much again as Jellyfin's settings folder takes. Jellyfin 10.10 and 12.4 were tried as the old one. It must not be newer than 12.4, because then its database is newer than PipFlick knows. The version is at the bottom of Jellyfin's Dashboard.

The films and series themselves are not copied. Both use the same files, so what you delete in one is gone in the other too.

## Switching it on

The steps are for Unraid. Elsewhere only the places to click are different.

1. **Look at Jellyfin and write down its folders.** On the Docker page click the Jellyfin icon, then **Edit**. You need:
   - **Repository.** If it contains `linuxserver`, step 4 has two more lines for you.
   - The **Host Path** that belongs to the Container Path `/config`. This guide takes `/mnt/user/appdata/jellyfin`. If yours is different, use yours.
   - Every line with films and series: **both** the Container Path and the Host Path.

   Leave the page without changing anything.
2. **Stop Jellyfin**: click its icon, then **Stop**. Its database must not be copied halfway through a change.
3. **Copy its settings folder.** Open the terminal (`>_` at the top right) and enter:
   ```sh
   cp -a /mnt/user/appdata/jellyfin /mnt/user/appdata/pipflick
   ```
   It is done when the next line to type in appears, which can take some minutes. The folder `pipflick` must not exist before. Otherwise the copy ends up inside it, and PipFlick starts empty.

   **Start Jellyfin again** the same way you stopped it. From here on nothing touches it.
4. **Add the PipFlick container.** Docker page, **Add Container**, at the bottom. Fill it in by hand: with Jellyfin's template one forgotten line is enough for PipFlick to change Jellyfin's own folder.
   - Name: `pipflick`
   - Repository: `ghcr.io/greencz/pipflick:latest`
   - Network Type: **Bridge**

   Then press **Add another Path, Port, Variable, Label or Device** once for each of these:

   | Config Type | Container side | Host side |
   |---|---|---|
   | Port | `8096` | `8097` |
   | Path | `/config` | `/mnt/user/appdata/pipflick`, the copy from step 3 |
   | Path | `/cache` | `/mnt/user/appdata/pipflick-cache`, a new folder |
   | Path | the same as in Jellyfin, for example `/media` | the same as in Jellyfin, for example `/mnt/user/media` |
   | Device | | `/dev/dri` |

   - **One Path line for every folder with films and series**, with **exactly the same Container Path** as Jellyfin has. Otherwise PipFlick takes them for new files and forgets what you watched.
   - `/dev/dri` is the graphics part of the processor, for converting video. Leave it out if `ls /dev/dri` in the terminal finds nothing, because then the container does not start.
   - **Only if Jellyfin's Repository contains `linuxserver`**, add two Variables. That image arranges its settings folder differently, and without them PipFlick stops right after the start:

     | Key | Value |
     |---|---|
     | `JELLYFIN_DATA_DIR` | `/config/data` |
     | `JELLYFIN_CONFIG_DIR` | `/config` |

   Before you press **Apply**, look once more: the line for `/config` ends with `pipflick`, not with `jellyfin`.

   With Docker Compose use [`compose.yml`](compose.yml) instead: put it into a folder of its own, change the folders in it, and enter `docker compose up -d` there. On Unraid that needs the Compose Manager plugin.
5. **Open `http://<address of the NAS>:8097`** and sign in with the same name and password as before. The first start takes longer, because the database is brought up to date. Your films are there, and what you watched is marked.
   - **It asks you to choose a language and make an account.** Don't: it found no settings. Stop PipFlick and compare the line for `/config` with steps 3 and 4.
   - **The page does not open.** Click the PipFlick icon, then **Logs**. If they say `Expected to find only .jellyfin-data`, your Jellyfin is the one from linuxserver, and the two Variables from step 4 are missing.
   - **Give it a name of its own**, so that you can tell the two apart: Dashboard, General, **Server name**. The copy still has the old one.
   - **For the first days use it in a browser.** The copy has the same identity as the old server, so Jellyfin's apps on phones and televisions can take the two for one.
6. **Connect Radarr, Sonarr and Bazarr**, if you use them. Open Dashboard, **Radarr, Sonarr and Bazarr**, and press **Set up step by step**. On a completely new server the last page of the first setup leads there too. It goes one thing at a time, every app can be skipped, and it can be left and continued later:
   - **Address and key.** The address is the one you open the app with, for example `http://192.168.1.10:7878`. Not `localhost`: inside its container that is PipFlick itself. The key is in each app under Settings, General, Security. PipFlick tries both at once and says what is wrong and what to do.
   - **Folders.** Radarr and Sonarr put files into their folder, and PipFlick has to look into the same one. PipFlick compares both sides, the names and sizes of files, and says how sure it is. If they differ, see below.
   - **Quality and languages.** Something sensible is chosen already. New things are only downloaded while enough room stays free: 50 GB, unless you change it under Requests.
   - **What works and what does not**, all on one page. The same page is there later, and administrators get one message when an app has not worked for a quarter of an hour.
   - **Try it with one title**, only if you want: choose a film or a series and watch it arrive. Nothing is downloaded before you press the button.

   Connections made with an older version stay as they were.

### When the folders do not match

Every container only sees the folders it was given, under the address on its own side. If PipFlick finds the same files under another address, nothing has to be changed. If it cannot find them:

1. On the Docker page of Unraid click Radarr, then **Edit**. Find the line with your films and note both sides: the **Host Path**, for example `/mnt/user/media`, and the **Container Path**, for example `/media`.
2. Click PipFlick, then **Edit**, **Add another Path**. Enter the same Host Path and the same Container Path, then **Apply**. Leave the other lines as they are.
3. In PipFlick open Dashboard, Libraries, and add the folder with films to a library for films, for example `/media/movies`.
4. Do the same for Sonarr with series.
5. Bazarr needs the folders of both, with the same Container Path, and has to be allowed to write there.
6. Open the setup again and press **Check again**.

With Docker Compose the line under `volumes:` is the same in all of them, for example `- /mnt/user/media:/media`.

Try it for a few days. What you watch in one is not known to the other.

## From outside, and messages to phones

At home `http://<address of the NAS>:8097` is enough. Browsers only allow messages to a phone or computer while PipFlick is closed at a **safe address that begins with https**. The same address also works away from home. This guide makes one like `https://flick.example.com` with a Cloudflare tunnel, so that no port has to be opened on the router. Needed: a domain that is at Cloudflare.

**YouTube needs a name too.** When PipFlick is opened by numbers, like `http://192.168.1.5:8097`, YouTube refuses many music videos in it, although their owners allow them on other websites. This is YouTube's rule and PipFlick cannot lift it. Opened by a name they play: the `https` address from this guide, or at home the name of the NAS if your network knows it, like `http://tower.local:8097`.

**Know this first.** Cloudflare's [terms](https://www.cloudflare.com/service-specific-terms-application-services/) limit sending video through the plans that are not Enterprise, and a tunnel with a public address counts. Many people do it at home, but Cloudflare may slow it down or switch it off. The sure ways are a private network such as Tailscale, or a reverse proxy of your own with a certificate and an open port. PipFlick works the same with them: steps 3 and 4 below apply to a proxy too.

1. **Make the tunnel.** In the Cloudflare dashboard open Networking, Tunnels, Create Tunnel, and give it a name. It shows a command with a long token. The token is a password: whoever has it can take over the tunnel. On the NAS run
   ```sh
   docker run -d --name cloudflared --restart unless-stopped cloudflare/cloudflared:latest tunnel --no-autoupdate run --token <TOKEN>
   ```
   After a moment the tunnel says **Healthy**. If not, something blocks port 7844 on the way out.
2. **Give it the address.** In the tunnel open Routes, Add route, Published application. Subdomain `flick`, your domain, and as the service `http://<address of the NAS>:8097`. Not `localhost`: inside its container that is the tunnel itself. Cloudflare adds the DNS entry.
3. **Tell PipFlick who stands in front.** Otherwise it takes everybody for somebody at home. Turn off Wi-Fi on a phone, open the new address and sign in. At home open Dashboard, Activity and look at the address of that sign-in. If it begins with `172.`, `10.` or `192.168.`, it is the tunnel: write exactly this address into Dashboard, Networking, **Known proxies**, save, and restart PipFlick. Sign in from the phone again: now a different, public address is shown.
4. **Leave these off** at Cloudflare for this address:
   - A login page of Cloudflare in front of it (Access). Apps and messages cannot get past it. PipFlick has its own sign-in, and nobody gets in without an account.
   - Rocket Loader (Speed, Settings). It changes the order in which the page loads.
   - A rule that caches everything.

   WebSockets have to stay **on** (Network). Watching together, chat and the bell need them.

**Does it work?** All of this from a phone without Wi-Fi:

- [ ] `https://flick.example.com` opens and you can sign in.
- [ ] A film plays.
- [ ] Bell, Settings, **Turn on messages here**, then **Send me a test**: the message shows up. On an iPhone or iPad put PipFlick on the home screen first (Share, Add to Home Screen) and open it from there. It needs iOS 16.4 or newer.
- [ ] Close PipFlick and have a friend invite you to watch something. The invitation arrives.
- [ ] While PipFlick is open, a new friend request moves the number at the bell at once, without loading the page again. That shows that WebSockets come through.

The server makes the keys for these messages itself and keeps them in `push-keys` in its data folder. Don't give that file to anybody. Without it, or with a new one, everybody only has to open PipFlick once and the messages go on.

## The Android app

PipFlick brings its own app for phones. Open `/web/#/phone` at the address of your PipFlick: a phone gets a button to download it, and a computer shows a code for the phone. Nobody needs an account for that. When you update PipFlick, the phones hear about a newer app within a day.

The same file is at [github.com/Greencz/pipflick-android](https://github.com/Greencz/pipflick-android/releases). If you built an app of your own, put it into the folder `phone-app` inside the data folder of PipFlick, and it is given out instead.

## Making it the only one

1. Stop both containers. Turn off **Autostart** of Jellyfin on the Docker page, so that it does not come back when the NAS restarts.
2. Edit PipFlick and give its port line Jellyfin's old number, usually `8096`.

Keep the old container and its settings folder until you are sure.

## Going back

Stop PipFlick and start Jellyfin. It is as you left it, only without what you watched in PipFlick. Don't give Jellyfin the settings folder PipFlick used: its database is newer.

## Updating

1. Stop PipFlick and copy its settings folder. The name has to be new each time:
   ```sh
   cp -a /mnt/user/appdata/pipflick /mnt/user/appdata/pipflick-before-update
   ```
2. On the Docker page press **Check for Updates**, then **apply update** at PipFlick. With Compose: `docker compose pull`, then `docker compose up -d`.
3. Open it and see whether everything is there. Then the copy can go.

**When something broke**, go back to the build from before. Every build has a tag of its own, listed at [the image's page](https://github.com/Greencz/pipflick/pkgs/container/pipflick). The one you run now is shown by

```sh
docker inspect pipflick --format '{{index .Config.Labels "org.opencontainers.image.version"}}'
```

Write it down before you update. To go back, stop PipFlick, put the copied folder back in place of the new one, and enter the old tag instead of `latest` in the Repository, for example `ghcr.io/greencz/pipflick:10945f048-afbd6c5d1`.
