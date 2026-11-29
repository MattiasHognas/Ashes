// expect: 64|5|30|12|7
// A fresh buffer heading an arena cell that does not escape (`Ashes.Byte.allocate(64) :: pieces |>
// total`) goes to an owned slot released after the borrowing call; the same head in a returned
// list, a let-bound cell in a loop and a loop accumulator keeps working, read after 1000 more
// buffers are built.
let recursive total (items: List(Bytes)) =
    match items with
        | [] -> 0
        | item :: rest -> Ashes.Byte.length(item) + total(rest)

let assemble (pieces: List(Bytes)) = Ashes.Byte.allocate(64) :: pieces |> total

let single (n: Int) = [Ashes.Byte.allocate(n)]

let pair (n: Int) = Ashes.Byte.allocate(n) :: []

let recursive gather n acc =
    if n == 0
    then acc
    else
        let cell = Ashes.Byte.allocate(n) :: []
        in gather(n - 1)(total(cell) + acc)

let recursive build n acc =
    if n == 0
    then acc
    else build(n - 1)(Ashes.Byte.allocate(3) :: acc)

let recursive noise n acc =
    if n == 0
    then acc
    else noise(n - 1)(Ashes.Byte.allocate(8) :: acc)

let a = assemble([])

let b = single(5)

let c =
    gather(7)([] |> total) + 2

let d = build(4)([])

let e = pair(7)

let filler =
    []
    |> noise(1000)
    |> total

Ashes.IO.print(Ashes.Text.fromInt(a) + "|" + Ashes.Text.fromInt(total(b)) + "|" + Ashes.Text.fromInt(c) + "|" + Ashes.Text.fromInt(total(d) + filler - filler) + "|" + Ashes.Text.fromInt(total(e)))
