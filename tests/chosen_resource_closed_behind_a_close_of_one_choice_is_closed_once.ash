// expect: 6000 read, 3750 closed
import Ashes.IO
import Ashes.IO.File
let path = "/dev/null"

let state file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> 1
        | Error(_) -> 0

// The third file gets the number of the closed first one.
let behindClose n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> (0, 0)
        | Ok(first) ->
            match Ashes.IO.File.open(path) with
                | Error(_) -> (0, 0)
                | Ok(second) ->
                    let chosen =
                        if n % 2 == 0
                        then first
                        else second
                    in
                        match Ashes.IO.File.close(first) with
                            | Error(_) -> (0, 0)
                            | Ok(_) ->
                                match Ashes.IO.File.open(path) with
                                    | Error(_) -> (0, 0)
                                    | Ok(third) ->
                                        let closed =
                                            match Ashes.IO.File.close(chosen) with
                                                | Ok(_) -> 1
                                                | Error(_) -> 0
                                        in (state(third), closed)

let behindStore n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> (0, 0)
        | Ok(first) ->
            match Ashes.IO.File.open(path) with
                | Error(_) -> (0, 0)
                | Ok(second) ->
                    let chosen =
                        if n % 4 == 0
                        then first
                        else second
                    in
                        let pair = (first, n)
                        in
                            let closed =
                                match Ashes.IO.File.close(chosen) with
                                    | Ok(_) -> 1
                                    | Error(_) -> 0
                            in
                                match pair with
                                    | (kept, _) -> (state(kept), closed)

let recursive rounds n read closed =
    if n == 0
    then Ashes.Text.fromInt(read) + " read, " + Ashes.Text.fromInt(closed) + " closed"
    else
        match (behindClose(n), behindStore(n)) with
            | ((a, b), (c, d)) -> rounds(n - 1)(read + a + c)(closed + b + d)

0
|> rounds(3000)(0)
|> Ashes.IO.print
