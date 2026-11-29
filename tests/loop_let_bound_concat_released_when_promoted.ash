// expect: 40
// A string loop parameter's successor is a let-bound concatenation (`let next = acc + "x"`) that the
// loop's other arm never reads. The concatenation becomes reference-counted only once the whole loop
// is lowered, after the binding was taken as an arena owner, so the back edge takes a reference of
// its own to it; the binding's own releases now become real ones too, and each iteration's string
// is released.
let recursive grow i acc =
    if i <= 0
    then Ashes.Text.byteLength(acc)
    else
        let next = acc + "x"
        in
            if i == 1000000
            then -1
            else grow(i - 1)(next)

""
|> grow(40)
|> Ashes.Text.fromInt
|> Ashes.IO.print
