// expect: k|7|16|k|7|1002000|1000
// A function generic over a numeric trait returns a tuple of scalars; its call asks the copy lowered
// at Int for an arena result, so the caller never releases what it receives: bound and unused, matched,
// at top level, inside a function and in a 1,000-iteration loop.
let pair y = (1, y + y)

let trio y = (1, y + y, y * 3)

let unused = pair(3)

let first =
    match pair(3) with
        | (a, b) -> Ashes.Text.fromInt(a + b)

let second =
    match trio(3) with
        | (a, b, c) -> Ashes.Text.fromInt(a + b + c)

let inside u =
    (let p = pair(u)
    in "k")

let summed u =
    match pair(u) with
        | (a, b) -> a + b

let recursive loop i acc =
    if i == 0
    then acc
    else
        match pair(i) with
            | (a, b) -> loop(i - 1)(acc + a + b)

let recursive count i acc =
    if i == 0
    then acc
    else
        let p = pair(i)
        in count(i - 1)(acc + 1)

Ashes.IO.print("k|" + first + "|" + second + "|" + inside(3) + "|" + Ashes.Text.fromInt(summed(3)) + "|" + Ashes.Text.fromInt(loop(1000)(0)) + "|" + Ashes.Text.fromInt(count(1000)(0)))
