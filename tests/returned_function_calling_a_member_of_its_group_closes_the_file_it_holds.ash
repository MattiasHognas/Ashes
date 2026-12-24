// file: group_member_held_input.txt = 0123456789
// expect: 2400 3300 closed
// Two functions of one recursive group: one opens a file and hands it to the other, which returns a
// function that reads the file and calls the first again. The returned function holds the file and
// the group member beside it, and the file is closed when it is gone. So is that of a function
// returned by the function it calls, which captures a text of its own. A form that left its files
// open would still hold descriptor 40, which Linux shows under /proc/self/fd.
let name = "group_member_held_input.txt"

let read fh n =
    match Ashes.IO.File.readChunk(fh)(n) with
        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
        | Error(_e) -> -1000000

let recursive both n =
    if n == 0
    then 0
    else
        let f =
            name
            |> Ashes.IO.File.open
            |> holdBoth
        in f(n) + f(0) + both(n - 1)
and holdBoth r =
    match r with
        | Ok(fh) ->
            given (x) ->
                if x > 1
                then read(fh)(2) + both(1) - both(1)
                else read(fh)(2)
        | Error(_e) ->
            given (x) -> -5000000

let labelled k =
    (let label = "k" + Ashes.Text.fromInt(k)
    in
        let recursive opened n =
            match Ashes.IO.File.open(name) with
                | Ok(fh) ->
                    given (x) ->
                        if x > 0
                        then read(fh)(n + 2) + opened(n)(x - 1)
                        else read(fh)(n + 2) + Ashes.Text.byteLength(label)
                | Error(_e) ->
                    given (x) -> -5000000
        in opened(1)(k))

let recursive rounds step n acc =
    if n == 0
    then acc
    else rounds(step)(n - 1)(acc + step(2))

let sums = [rounds(both)(300)(0), rounds(labelled)(300)(0)]

let leftOpen =
    match Ashes.IO.File.exists("/proc/self/fd/40") with
        | Ok(found) ->
            if found
            then "open"
            else "closed"
        | Error(_e) -> "closed"

let recursive line xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> line(rest)(acc + Ashes.Text.fromInt(x) + " ")

Ashes.IO.print(line(sums)("") + leftOpen)
