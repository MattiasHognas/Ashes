// expect-compile-error: ASH008
// A `Result` holding a file whose first match closes the file consumes the value: a second match
// would bind the closed file, read from it and close it again, which used to compile and give
// -999999. It is a use after move, as for a resource binding.
let read fh =
    match Ashes.IO.File.readChunk(fh)(1) with
        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
        | Error(_e) -> -1000000

let round v =
    (let r = Ashes.IO.File.open("input.txt")
    in
        let a =
            match r with
                | Ok(fh) ->
                    match Ashes.IO.File.close(fh) with
                        | Ok(_u) -> 1
                        | Error(_e) -> -7000000
                | Error(_e) -> -5000000
        in
            let b =
                match r with
                    | Ok(fh) -> read(fh)
                    | Error(_e) -> -5000000
            in a + b + v - v)

1
|> round
|> Ashes.Text.fromInt
|> Ashes.IO.print
