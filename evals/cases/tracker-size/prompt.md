Releases from one of my trackers all show 0 B. This is what it answers, straight from my server:

```
2026-12-20 21:14:07 [torznab] user=marlow.quill@postbox.example ip=203.0.113.77 GET https://feeds.quillhoard.example/api?t=search&passkey=9f3c71be40d2a85e6b17c0f4d29ae583
<rss version="2.0" xmlns:torznab="http://torznab.com/schemas/2015/feed"><channel><title>QuillHoard - marlow_quill</title>
<item>
  <title>Harbour.Lights.2024.1080p.WEB-DL.DDP5.1.H.264-TIDE</title>
  <guid>https://quillhoard.example/torrents/88213</guid>
  <link>https://feeds.quillhoard.example/dl/88213.torrent?passkey=9f3c71be40d2a85e6b17c0f4d29ae583</link>
  <pubDate>Sun, 20 Dec 2026 20:58:11 +0000</pubDate>
  <size>11.7 GiB</size>
  <torznab:attr name="seeders" value="41"/>
  <torznab:attr name="peers" value="44"/>
</item></channel></rss>
saved to /srv/marlow/bigarr/logs/torznab-20261220.xml
```

Fix it, with a test on this answer.
