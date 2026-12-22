---
title: Network and security
index: 5
---

# Network and security

These pages show how a program answers web requests, talks to other programs over the network, and
protects its data.

## Write a web server

- [Serve an HTTP API](serve-http.html): answer requests with text or JSON. Start here.
- [Use cookies and middleware](use-cookies-and-middleware.html): remember something about a visitor,
  and run code around every request.
- [Sign users in and protect routes](protect-routes.html): let only some users open a page.
- [Send server-sent events](send-server-sent-events.html): push updates from the server to a
  browser.
- [Use WebSockets](use-websockets.html): exchange messages in both directions, as in a chat.
- [Stream uploads and responses](stream-http-bodies.html): work through large uploads and answers a
  piece at a time.
- [Set limits for the HTTP server](configure-the-http-server.html): serve more clients at once,
  accept larger requests, and see why a request was refused.

## Get something from a web server

- [Send HTTP requests](use-httpclient.html): fetch a page, read JSON and send data with `HttpClient`.
  Start here.
- [Change how HttpClient works](configure-httpclient.html): keep cookies, follow redirects, and ask for
  compressed answers.
- [Download a large file](download-large-files.html): save an answer piece by piece, with little memory.
- [Read server-sent events](read-server-sent-events.html): print each piece of news when the server
  sends it.
- [Connect to a WebSocket](connect-to-a-websocket.html): send and receive messages over a connection
  that stays open.

For code that runs in a web page, see [Use HttpClient on a web
page](../web/use-httpclient-on-a-web-page.html).

## Use a protocol of your own

- [Use network sockets](use-the-network.html): send bytes between two programs with TCP or UDP.
- [Use sockets with async and await](use-async-sockets.html): the same with `async` methods, for a
  great number of connections.
- [Handle network errors](handle-network-errors.html): set timeouts, and keep a server running when
  a connection breaks.
- [Connect with TLS](use-https.html): encrypt a connection and check who the server is.

## Protect data

- [Use cryptography](use-cryptography.html): compute hashes, create random keys, encrypt data and
  check signatures.
- [Check a certificate](check-a-certificate.html): find out whether you can trust one.
