// expect: 1 1 1
// file: top_level_holder_input.txt = abcd
// A top-level function holding a file is returned by another top-level function, whose region
// closure took a reference to it that nothing released: the function, its environment and the
// file's keeper stayed live at exit and the file was never closed. The reference has an owned slot
// of the program entry. Every read, the last one after both calls, finds the file open.
let hold v =
    match Ashes.IO.File.open("top_level_holder_input.txt") with
        | Error(_e) ->
            given (x) -> -1000000
        | Ok(fh) ->
            given (x) ->
                match Ashes.IO.File.readChunk(fh)(x) with
                    | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                    | Error(_e) -> -1000000

let g = hold(1)

let pick v = g

let once v =
    (let f = pick(v)
    in f(1))

let a = once(1)

let b = once(2)

let c = g(1)

Ashes.IO.print(Ashes.Text.fromInt(a) + " " + Ashes.Text.fromInt(b) + " " + Ashes.Text.fromInt(c))
