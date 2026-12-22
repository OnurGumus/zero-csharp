---
title: The web
index: 9
---

# The web

Your C# or F# program can run in a web browser. It is compiled to **WebAssembly**, a format for
compiled programs that every current browser can run. Pick the page that matches what you want
to do.

## Run a program in WebAssembly

- [Build for WebAssembly](build-for-webassembly.html) compiles a console program and runs it in
  your terminal. It also lists what works differently from a native program.

## Put C# or F# on a web page

- [Make web components](make-web-components.html) builds a counter with two buttons, entirely
  in C# or F#. Start here if you want to see how a click reaches your code.
- [Keep a page's state in C#](keep-page-state-in-csharp.html) builds a board with cards that
  you can drag. JavaScript draws it, and C# holds the cards and the rules.
- [Use HttpClient on a web page](use-httpclient-on-a-web-page.html) gets data from the server
  while the page is open.
- [Show the page before the module loads](prerender-a-page.html) writes the first view into the
  HTML when you build, so that visitors don't wait in front of an empty page.

## Build a whole web application

- [Build a full-stack todo list](todomvc.html) has a page, a server and a database. The page
  and the server share the same rules, and the list is still there after a restart.

To write only the server, see [Serve HTTP](../network/serve-http.html). To try programs without
installing anything, see [Try the samples in your browser](../../get-started/browser.html).
