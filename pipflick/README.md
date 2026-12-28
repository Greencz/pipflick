# Running PipFlick next to Jellyfin

PipFlick gets its own container, its own port and its own **copy** of the settings. Jellyfin keeps running until you switch it off yourself, and going back means starting it again.

Needed: about 3 GB free for the image, and as much again as Jellyfin's settings folder takes.

## Switching it on

1. **Stop Jellyfin** for a moment, so that its database is not copied halfway through a change.
2. **Copy its settings folder**, for example on Unraid in a terminal:
   ```sh
   cp -a /mnt/user/appdata/jellyfin /mnt/user/appdata/pipflick
   ```
3. **Start Jellyfin again.** From here on nothing touches it.
4. **Add the PipFlick container** with [`compose.yml`](compose.yml), or by hand:
   - Image `ghcr.io/greencz/pipflick:latest`
   - Port `8097` outside, `8096` inside
   - `/config` is the copy from step 2
   - `/cache` is a new empty folder
   - The folders with films and series with **exactly the same paths inside the container** as Jellyfin has. Otherwise it takes them for new files and forgets what you watched.
   - `/dev/dri` as a device, for converting video on the graphics part of the processor
5. **Open `http://<address of the NAS>:8097`** and sign in as before. The first start takes longer, because the database is brought up to date.
6. **Connect Radarr, Sonarr and Bazarr** in Dashboard, Connected apps. Their keys are in the settings of each app under General.

Try it for a few days. What you watch in one is not known to the other.

## Making it the only one

Stop the Jellyfin container and give PipFlick its port. Keep the old container and its settings folder until you are sure.

## Going back

Stop PipFlick and start Jellyfin. Don't give Jellyfin the settings folder PipFlick used: its database is newer.

## Updating

Pull the image again and recreate the container. Every build also has a tag of its own (`<server>-<web>`), so an older one can be used when something broke. Copy the settings folder before updating.
