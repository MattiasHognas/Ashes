// expect: 31200 closed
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

// The file opened behind the choice gets the number a second close would close.
let ifChoice n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            match Ashes.IO.File.open(path) with
                | Error(_) -> 0
                | Ok(second) ->
                    let read =
                        let chosen =
                            if n % 2 == 0
                            then first
                            else second
                        in state(chosen) * state(chosen)
                    in
                        match Ashes.IO.File.open(path) with
                            | Error(_) -> 0
                            | Ok(third) -> read * state(third)

let nestedChoice n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            match Ashes.IO.File.open(path) with
                | Error(_) -> 0
                | Ok(second) ->
                    let chosen =
                        match n % 4 with
                            | 0 -> first
                            | 1 -> second
                            | _ ->
                                if n % 4 == 2
                                then first
                                else
                                    match Ashes.IO.File.open(path) with
                                        | Ok(own) -> own
                                        | Error(_) -> second
                    in state(chosen)

let closedChoice n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            match Ashes.IO.File.open(path) with
                | Error(_) -> 0
                | Ok(second) ->
                    let chosen =
                        if n % 2 == 0
                        then first
                        else second
                    in shut(chosen)

// A function reads the choice, and one reads a file that may be chosen afterwards.
let heldChoice n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            match Ashes.IO.File.open(path) with
                | Error(_) -> 0
                | Ok(second) ->
                    let chosen =
                        if n % 2 == 0
                        then first
                        else second
                    in
                        let read =
                            given (u: Int) -> state(chosen)
                        in read(1) * read(2)

let readBeside n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            match Ashes.IO.File.open(path) with
                | Error(_) -> 0
                | Ok(second) ->
                    let read =
                        given (u: Int) -> state(first)
                    in
                        let one =
                            let chosen =
                                if n % 2 == 0
                                then first
                                else second
                            in state(chosen)
                        in one * read(1)

// A choice stored, handed to a function that closes it, and matched where it is made.
let storedChoice n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            match Ashes.IO.File.open(path) with
                | Error(_) -> 0
                | Ok(second) ->
                    let pair =
                        (if n % 2 == 0
                        then first
                        else second, 1)
                    in
                        match pair with
                            | (file, one) -> state(file) * one

let passedChoice n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            match Ashes.IO.File.open(path) with
                | Error(_) -> 0
                | Ok(second) ->
                    shut(if n % 2 == 0
                    then first
                    else second)

let matchedChoice n =
    (let first = Ashes.IO.File.open(path)
    in
        let second = Ashes.IO.File.open(path)
        in
            match if n % 2 == 0
            then first
            else second with
                | Ok(file) -> state(file)
                | Error(_) -> 0)

// A choice of two values holding a file, which may be read again under their own names.
let valueChoice n =
    (let first = Ashes.IO.File.open(path)
    in
        let second = Ashes.IO.File.open(path)
        in
            let chosen =
                if n % 2 == 0
                then first
                else second
            in
                match chosen with
                    | Ok(file) -> state(file)
                    | Error(_) -> 0)

// A chosen file is read again under its first name, inside the binding and behind it, and the binding
// is closed or stored although the first name was read.
let namedAgain n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            match Ashes.IO.File.open(path) with
                | Error(_) -> 0
                | Ok(second) ->
                    let inside =
                        let chosen =
                            if n % 2 == 0
                            then first
                            else second
                        in state(chosen) * state(first)
                    in
                        match Ashes.IO.File.readChunk(first)(2) with
                            | Ok(_) -> inside * state(second)
                            | Error(_) -> 0

let closedBehindRead n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            match Ashes.IO.File.open(path) with
                | Error(_) -> 0
                | Ok(second) ->
                    let chosen =
                        if n % 3 == 0
                        then first
                        else
                            if n % 3 == 1
                            then second
                            else
                                match Ashes.IO.File.open(path) with
                                    | Ok(own) -> own
                                    | Error(_) -> second
                    in
                        let read = state(first)
                        in
                            if n % 2 == 0
                            then read * shut(chosen)
                            else read

let storedBehindRead n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            match Ashes.IO.File.open(path) with
                | Error(_) -> 0
                | Ok(second) ->
                    let chosen =
                        if n % 2 == 0
                        then first
                        else second
                    in
                        let read = state(first)
                        in
                            match (chosen, read) with
                                | (file, one) -> state(file) * one

let valueNamedAgain n =
    (let first = Ashes.IO.File.open(path)
    in
        let second = Ashes.IO.File.open(path)
        in
            let one =
                let chosen =
                    if n % 2 == 0
                    then first
                    else second
                in
                    match chosen with
                        | Ok(file) -> state(file)
                        | Error(_) -> 0
            in
                match first with
                    | Ok(file) -> one * state(file)
                    | Error(_) -> 0)

let recursive rounds n count =
    if n == 0
    then count
    else rounds(n - 1)(count + namedAgain(n) + closedBehindRead(n) + storedBehindRead(n) + valueNamedAgain(n) + ifChoice(n) + nestedChoice(n) + closedChoice(n) + heldChoice(n) + readBeside(n) + storedChoice(n) + passedChoice(n) + matchedChoice(n) + valueChoice(n))

Ashes.IO.print(Ashes.Text.fromInt(rounds(2400)(0)) + " closed")
