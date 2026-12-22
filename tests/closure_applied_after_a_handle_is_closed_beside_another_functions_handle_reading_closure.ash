// file: handle_input.txt = abcd
// expect: 7 7
// A closure reading a file handle in one function says nothing about the closures of another: the
// second function closes its own handle, and the closure it applies afterwards captures only a
// number, so nothing there is a use after close. The two bindings of `countBytes` give its closure
// the temp number the other function's closure has.
import Ashes.IO
import Ashes.IO.File
let countBytes (skipped: Int) =
    match Ashes.IO.File.open("handle_input.txt") with
        | Error(_e) -> -1
        | Ok(fh) ->
            let one = 1
            in
                let two = 2
                in
                    Unit |> (given (_) ->
                        match Ashes.IO.File.readChunk(fh)(8) with
                            | Error(_) -> -2
                            | Ok(chunk) -> Ashes.Text.byteLength(chunk) + 3)

let closeIt (answer: Int) =
    match Ashes.IO.File.open("handle_input.txt") with
        | Error(_e) -> -1
        | Ok(fh) ->
            let closed = Ashes.IO.File.close(fh)
            in
                Unit |> (given (_) -> answer)

Ashes.IO.print(Ashes.Text.fromInt(countBytes(0)) + " " + Ashes.Text.fromInt(closeIt(7)))
