// expect: first second second|relayed|read closed|once
import Ashes.IO
import Ashes.IO.File
let path = "/dev/null"

// Every branch closes the parameter once.
let pick c x =
    if c
    then
        match Ashes.IO.File.close(x) with
            | Ok(_) -> "first"
            | Error(m) -> m
    else
        let _ = Ashes.IO.File.readLine(x)
        in
            match Ashes.IO.File.close(x) with
                | Ok(_) -> "second"
                | Error(m) -> m

let arm n =
    match Ashes.IO.File.open(path) with
        | Error(m) -> m
        | Ok(f) ->
            match n with
                | 0 -> pick(true)(f)
                | 1 -> pick(false)(f)
                | _ -> pick(false)(f)

// Not proven to close or keep the file: `ends` is a parameter here, not the function below.
let ends x = Ashes.IO.File.close(x)

let apply ends x =
    (let r = ends(x)
    in "relayed")

let relayed =
    match Ashes.IO.File.open(path) with
        | Error(m) -> m
        | Ok(f) ->
            let text =
                apply(given (h) -> 3)(f)
            in
                let _ = Ashes.IO.File.close(f)
                in text

// A function that captured the file does not keep the scope from closing it.
let captured =
    match Ashes.IO.File.open(path) with
        | Error(m) -> m
        | Ok(f) ->
            let read =
                given (n: Int) ->
                    match Ashes.IO.File.readChunk(f)(n) with
                        | Ok(_) -> "read"
                        | Error(_) -> "closed"
            in
                let before = read(1)
                in
                    let _ = Ashes.IO.File.close(f)
                    in before + " " + read(1)

// A function that would close the file and is never applied closes nothing.
let unapplied =
    match Ashes.IO.File.open(path) with
        | Error(m) -> m
        | Ok(f) ->
            let later =
                given (u: Int) -> Ashes.IO.File.close(f)
            in
                match Ashes.IO.File.close(f) with
                    | Ok(_) -> "once"
                    | Error(m) -> m

Ashes.IO.print(arm(0) + " " + arm(1) + " " + arm(2) + "|" + relayed + "|" + captured + "|" + unapplied)
