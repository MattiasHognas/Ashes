// expect: 3000 open
import Ashes.IO
import Ashes.IO.File
import Ashes.Text
// Read, then closed; read in the branch that does not close; closed by a function literal that is
// written in front of the read and never applied before it.
let readThenClose file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Error(_) -> 0
        | Ok(_) ->
            match Ashes.IO.File.close(file) with
                | Ok(_) -> 1
                | Error(_) -> 0

let eitherWay file n =
    if n % 2 == 0
    then
        match Ashes.IO.File.close(file) with
            | Ok(_) -> 1
            | Error(_) -> 0
    else
        match Ashes.IO.File.readChunk(file)(4) with
            | Ok(_) -> readThenClose(file)
            | Error(_) -> 0

let closerFirst file =
    (let shut =
        given (u: Int) ->
            match Ashes.IO.File.close(file) with
                | Ok(_) -> u
                | Error(_) -> 0
    in
        match Ashes.IO.File.readChunk(file)(4) with
            | Ok(_) -> shut(1)
            | Error(_) -> 0)

let openedBy use =
    match Ashes.IO.File.open("/dev/null") with
        | Ok(file) -> use(file)
        | Error(_) -> 0

let recursive rounds n count =
    if n == 0
    then count
    else
        rounds(n - 1)(count + openedBy(readThenClose) + openedBy(given (file) -> eitherWay(file)(n)) + openedBy(closerFirst))

Ashes.IO.print(Ashes.Text.fromInt(rounds(1000)(0)) + " open")
