// expect: 12000 closed
import Ashes.IO
import Ashes.IO.File
let path = "/dev/null"

let shut file =
    match Ashes.IO.File.close(file) with
        | Ok(_) -> 1
        | Error(_) -> 0

let state file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> 1
        | Error(_) -> 0

let maybeShut (file: FileHandle) (shuts: Bool) =
    if shuts
    then shut(file)
    else state(file)

let eachBranch n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(file) ->
            let pair =
                if n % 2 == 0
                then (file, 1)
                else (file, 2)
            in
                match pair with
                    | (kept, _) -> state(kept)

let behindUnprovenCall n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(file) ->
            let read = maybeShut(file)(false)
            in
                let pair = (file, n)
                in
                    match pair with
                        | (kept, _) -> state(kept) * read

let storedAgainFromTuple n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(file) ->
            let pair = (file, n)
            in
                match pair with
                    | (kept, _) ->
                        let other = (kept, n + 1)
                        in
                            match other with
                                | (last, _) -> state(last)

let capturedBesideStore n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(file) ->
            let read k = state(file)
            in
                let pair = (file, n)
                in
                    match pair with
                        | (kept, _) -> state(kept) * read(n)

let recursive rounds n count =
    if n == 0
    then count
    else rounds(n - 1)(count + eachBranch(n) + behindUnprovenCall(n) + storedAgainFromTuple(n) + capturedBesideStore(n))

Ashes.IO.print(Ashes.Text.fromInt(rounds(3000)(0)) + " closed")
