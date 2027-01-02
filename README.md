<p align="center"><a href="https://pipflick.com"><img src="pipflick/pictures/banner.webp" width="820" alt="PipFlick: your films, your friends, one bucket. Two robins sit in a bucket of popcorn"></a></p>

<p align="center"><b>Film nights with friends, from your own server.</b></p>

<p align="center">
<a href="https://pipflick.com"><b>Website</b></a> ·
<a href="#start-it-in-five-minutes"><b>Start it</b></a> ·
<a href="#what-you-can-do"><b>What you can do</b></a> ·
<a href="https://github.com/Greencz/pipflick-android/releases/latest/download/PipFlick.apk"><b>Android app</b></a> ·
<a href="pipflick/README.md"><b>Guide for Jellyfin users</b></a>
</p>

PipFlick plays your own films and series on your computer, phone and TV, and it is made for watching them **together**. Everybody
sits at home, everybody sees the same second, and the chat is right beside the film. It runs on your own computer or NAS, it is
free, and there is no subscription.

New here? [**pipflick.com**](https://pipflick.com) shows one whole film evening, from "What shall we watch?" to "Good night".

![Three friends watch the same film. The chat is beside the picture, and a laugh and a heart have just come in](pipflick/pictures/together.webp)

## How it works

![Your films go into PipFlick on your own computer. Browsers, phones and TVs play them from there](pipflick/pictures/how-it-works.svg)

1. **You have films** in a folder on a computer or NAS. PipFlick reads the folder and finds posters, descriptions and subtitles.
2. **PipFlick runs next to them** in Docker. People open it in a browser or in the Android app and sign in with the account you gave them.
3. **You press "Watch together"** and pick friends, or send a link or a QR code. Everybody gets the film from your server, and the
   server tells all of them where the film is. One person pauses, and it pauses for all.
4. **Something is missing?** If you connect Radarr and Sonarr, people can ask for it inside PipFlick and hear when it is here.

PipFlick brings no films of its own. What you put in or connect is up to you, and to the law where you live.

## What you can do

### Watch together

- **The same second for everybody.** Play, pause and jumps count for the whole group.
- **Somebody falls behind?** The group decides: everybody waits, the late one catches up a little faster, or it only shows.
- **Chat** beside the film or below it, never on top of it, and **reactions** that everybody sees.
- **Not only your films.** YouTube, Vimeo, video files and streams from the internet work too.
- **Vote.** Everybody suggests titles and ticks what they would watch. The most votes win, and chance breaks a tie.
- **Plan a film night.** Friends say whether they are coming, get a reminder, and can put it into their calendar.
- **Come late.** You join through a link or a QR code and are at the right second.
- **Groups last.** Yours are still there tomorrow, with their chat and what comes next.

<p align="center">
<img src="pipflick/pictures/phone-plan.webp" width="32%" alt="A planned film night: who is coming and who has not answered yet">
<img src="pipflick/pictures/phone-vote.webp" width="32%" alt="Three suggested films with the votes of everybody in the group">
<img src="pipflick/pictures/phone-notifications.webp" width="32%" alt="Notifications about lists, plans and friends">
</p>

### Find something, or ask for it

- **Discover** what is popular, new or coming soon, and filter it by genre, years, length, rating and language.
- **Ask for a film, a series or only one season**, and choose the quality. You see how far it is and how long it still takes.
- **Me too.** If a friend already asked for it, one press is enough, and both of you hear when it arrives.
- Works with your own **Radarr** and **Sonarr**. A guided setup connects them and says what is wrong when something is.

![Discover: popular films with ratings, filters and a button to get each of them](pipflick/pictures/discover.webp)

### Subtitles that fit

- **More than 180 languages** through your own **Bazarr**, also while the film is already playing.
- **PipFlick says which ones fit** your film, and offers others when they don't.
- **Too early or too late?** Move them while you watch. It is remembered for that film.
- **Size, colour and place** are yours, on all devices or only on this one.

![The subtitles panel in the player, with a note that these do not fit and a button to choose others](pipflick/pictures/subtitles.webp)

### Friends, lists and hours

- **Lists** you fill alone or with friends, also with titles that are not here yet.
- **Statistics:** what you watched, and who of you watched most. What nobody has to know, you can hide.
- **Notifications** about invitations, plans, new episodes and films that have arrived, also while PipFlick is closed. Each kind can
  be switched off, and in your quiet hours it keeps still.

![Statistics: hours for each day, and a comparison with friends](pipflick/pictures/statistics.webp)

### On the phone

The [Android app](https://github.com/Greencz/pipflick-android) keeps films on the phone for the train and can fetch the next episodes
by itself. It has a sleep timer, a small window, a widget and a lock. Every PipFlick gives the app to its people on the page
`/web/#/phone`, and the updates too. On an iPhone or iPad, open PipFlick in Safari and put it on the home screen.

<p align="center">
<img src="pipflick/pictures/phone-home.webp" width="32%" alt="The home page on a phone">
<img src="pipflick/pictures/phone-film.webp" width="32%" alt="A film that is saved on the phone">
<img src="pipflick/pictures/phone-ask.webp" width="32%" alt="Asking for a film, with a choice of two qualities">
</p>

### On the TV

On a TV, PipFlick shows large pictures and a menu on the left, and everything works with the remote control. You sign in by scanning
a code with your phone.

![PipFlick on a TV: one large film on top, and the films you have begun](pipflick/pictures/tv.webp)

### And everything Jellyfin can do

PipFlick is built on Jellyfin. Music, photos, books, live TV, several people with their own rights, children's accounts and video
conversion on the graphics card are all still there.

## What works where

| | |
| --- | --- |
| Computer | Any current browser |
| Android phone and tablet | [The app](https://github.com/Greencz/pipflick-android), Android 6 or newer |
| iPhone and iPad | In Safari, from the home screen. Messages need iOS 16.4 or newer |
| Android TV, Google TV, Fire TV | In the code of the app, comes with its next version (1.14) |
| LG, Samsung, Xbox, Fire TV with Vega | In the browser of the TV, or [an app you pack yourself](https://github.com/Greencz/pipflick-web/tree/next/tv). Not in the stores yet |

The TV versions are new and were only tried on a computer so far, not on real TVs.

PipFlick's own pages are in English and Czech. What comes from Jellyfin is in many more languages.

## Start it in five minutes

You need [Docker](https://docs.docker.com/get-docker/), a processor from Intel or AMD, and about 3 GB of room.

1. Make a folder with a file called `compose.yml` in it, and change `/path/to/your/films`:

   ```yaml
   services:
     pipflick:
       image: ghcr.io/greencz/pipflick:latest
       restart: unless-stopped
       ports:
         - "8096:8096"
       volumes:
         - ./config:/config
         - ./cache:/cache
         - /path/to/your/films:/media
   ```

2. Open a terminal in that folder and start it:

   ```sh
   docker compose up -d
   ```

3. Open `http://localhost:8096`, or the address of your NAS instead of `localhost`. Choose a name and a password, and tell PipFlick
   that your films are in `/media`.
4. Give your friends an account, press **Watch together**, and play.

**Already using Jellyfin?** [This guide](pipflick/README.md) sets PipFlick up beside it, with everything you have watched. Your Jellyfin
stays as it is. The guide also explains how to reach PipFlick from outside, how to connect Radarr, Sonarr and Bazarr, and how to update.

**A Raspberry Pi, a Mac or another ARM computer?** There is no ready image yet, but you can build one:

```sh
git clone https://github.com/Greencz/pipflick.git
git clone https://github.com/Greencz/pipflick-web.git
cd pipflick
docker build -f pipflick/Dockerfile --build-context web-source=../pipflick-web -t pipflick .
```

## Where the code is

| | |
| --- | --- |
| **pipflick** (here) | The server, in C#. It also builds the Docker image |
| [pipflick-web](https://github.com/Greencz/pipflick-web) | Everything you see, in TypeScript and React. Also the apps for TVs |
| [pipflick-android](https://github.com/Greencz/pipflick-android) | The app for Android |

Our work is on the branch `next`: every commit that is not in Jellyfin's `release-12.z`. To build the server alone, follow
[README.jellyfin.md](README.jellyfin.md).

## Something does not work, or you have an idea?

[Write it down here](https://github.com/Greencz/pipflick/issues/new/choose), also when it is about the web app, the Android app or a TV.
Say what you did, what happened, and on which device. Please leave out passwords, keys and the address of your server.

## Thanks, and the licence

PipFlick is built on [Jellyfin](https://jellyfin.org), the free software media system, and exists because of the work of
[its contributors](CONTRIBUTORS.md). It is a project of its own: the Jellyfin team neither makes nor supports it, so please don't
report problems with PipFlick to them.

GNU General Public License, version 2, the same as Jellyfin. See [LICENSE](LICENSE).

The films in the pictures are invented. They belong to the birds.
