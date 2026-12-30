# LC_ALL=C makes length count bytes. The two counts that include the HTML
# itself settle once substituting them no longer changes the page length.
function bytes(n) {
    return n < 1000 ? n : sprintf("%d,%03d", n / 1000, n % 1000)
}

{ template = template $0 "\n" }

END {
    fs = ext == "fs"
    sub(/@ROOT@/, fs ? "../../" : "../", template)
    sub(/@EXT@/, ext, template)
    sub(/@LANG@/, fs ? "F#" : "C#", template)
    sub(/@OTHER@/, fs ? "../" : "fsharp/", template)
    sub(/@ALT@/, fs ? "C#" : "F#", template)
    sub(/@WASM@/, bytes(wasm), template)
    sub(/@JS@/, bytes(js), template)
    page = template
    do {
        html = length(page)
        page = template
        sub(/@HTML@/, bytes(html), page)
        sub(/@TOTAL@/, bytes(wasm + js + html), page)
    } while (length(page) != html)
    printf "%s", page
}
