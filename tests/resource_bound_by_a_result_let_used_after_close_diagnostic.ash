// expect-compile-error: ASH006
// A file bound by `let?` is owned by the body as a match arm owns it: reading it after closing it
// is reported, where it used to compile and fail at run time.
let closed v =
    (let? fh = Ashes.IO.File.open("input.txt")
    in
        match Ashes.IO.File.close(fh) with
            | Ok(_u) -> Ashes.IO.File.readChunk(fh)(1)
            | Error(e) -> Error(e))

Ashes.IO.print(match closed(1) with
    | Ok(t) -> t
    | Error(e) -> e)
