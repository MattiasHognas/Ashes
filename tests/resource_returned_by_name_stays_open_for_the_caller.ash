// expect: open open four open 3000
import Ashes.IO
import Ashes.IO.File
let state file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> "open"
        | Error(_) -> "closed"

let opened path =
    match Ashes.IO.File.open(path) with
        | Ok(file) -> file
        | Error(m) -> Ashes.IO.panic(m)

// The value is returned under another name, on one branch only.
let result n =
    (let value = Ashes.IO.File.open("/dev/null")
    in
        let same = value
        in
            if n == 4
            then Error("four")
            else same)

let stateOf value =
    match value with
        | Ok(file) -> state(file)
        | Error(m) -> m

// Closed once a round by the binding that took it, or the rounds run out of files.
let recursive rounds n count =
    if n == 0
    then count
    else
        let file = opened("/dev/null")
        in
            let next =
                if state(file) == "open"
                then count + 1
                else count
            in rounds(n - 1)(next)

let first = opened("/dev/null")

Ashes.IO.print(state(first) + " " + stateOf(result(1)) + " " + stateOf(result(4)) + " " + state(first) + " " + Ashes.Text.fromInt(rounds(3000)(0)))
