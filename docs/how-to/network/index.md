---
title: Network and security
index: 5
---

# Network and security

If you type `/hello/Ada` into a browser and expect to see `Hello Ada`,
there are two programs involved. Which one are you writing?

- **The program asking for the greeting.** [Use HttpClient](../libraries/optional-libraries.html#http-and-https)
  to send a request and read the response.
- **The program answering.** [Serve an HTTP API](serve-http.html).
  One route handles different names. Try changing the address to see
  when the rule stops matching.

## Work closer to the connection

[Use the network](use-the-network.html) sends 100 bytes to an echo server
and checks the reply. You'll see why one read can return just part of a message.
[Connect with TLS](use-https.html) walks through a connection and an HTTP
request written by hand.

[Use cryptography](use-cryptography.html) covers the library's individual
operations, including checking a signature and obtaining random bytes.
