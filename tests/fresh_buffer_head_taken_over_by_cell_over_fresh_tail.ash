// expect: 8|9|9|9|abcxab
// A fresh buffer consed onto a fresh reference-counted list (`Ashes.Byte.allocate(n) :: make(n)`)
// is taken over by the reference-counted cell instead of retained, so dropping the list releases
// it; a named buffer and fresh strings in the same shape keep their own owners, and every list is
// read after 1000 more buffers are built.
let recursive total (items: List(Bytes)) =
    match items with
        | [] -> 0
        | item :: rest -> Ashes.Byte.length(item) + total(rest)

let recursive slen (items: List(Str)) =
    match items with
        | [] -> 0
        | item :: rest -> Ashes.Text.byteLength(item) + slen(rest)

let make (n: Int) = [Ashes.Byte.allocate(n)]

let names (n: Int) = [Ashes.Text.fromInt(n) + "abc"]

let recursive widen (n: Int) (text: Str) =
    if n == 0
    then text
    else widen(n - 1)(text + "ab")

let keep (n: Int) =
    (let xs = Ashes.Byte.allocate(n) :: make(n)
    in xs)

let twice (n: Int) = Ashes.Byte.allocate(n) :: Ashes.Byte.allocate(n + 1) :: make(n - 1)

let strings (n: Int) = widen(n)("x") :: names(n)

let recursive noise n acc =
    if n == 0
    then acc
    else noise(n - 1)(Ashes.Byte.allocate(8) :: acc)

let a = keep(4)

let b = twice(3)

let c = strings(2)

let filler =
    []
    |> noise(1000)
    |> total

let shared = Ashes.Byte.allocate(6)

let d = shared :: make(3)

let e =
    match strings(1) with
        | first :: _ -> first
        | [] -> "none"

Ashes.IO.print(Ashes.Text.fromInt(total(a)) + "|" + Ashes.Text.fromInt(total(b) + filler - filler) + "|" + Ashes.Text.fromInt(slen(c) + Ashes.Byte.length(shared) - 6) + "|" + Ashes.Text.fromInt(total(d)) + "|" + "abc" + e)
