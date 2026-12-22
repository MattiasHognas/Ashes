// expect: a5 used! 43
// A record's counted closure captures a string parameter passed in an if branch of a match arm, the head of a list the caller releases
// right after the call. The value is read after later allocations reused the caller's arena.
// Twin beside a used helper whose closure the closure data gate declines.
type Box =
    | reader: Int -> Str

let box (s: Str) =
    Box(reader = given (u: Int) -> s)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let make (n: Int) =
    (let parts = ["a" + Ashes.Text.fromInt(n), "b"]
    in
        match parts with
            | [] -> box("none")
            | head :: _ ->
                if n > 3
                then box(head)
                else box("small"))

let b = make(5)

let n1 = Ashes.Text.fromInt(77777777)

let n2 = Ashes.Text.fromInt(77777777)

let n3 = Ashes.Text.fromInt(77777777)

let n4 = Ashes.Text.fromInt(77777777)

let n5 = Ashes.Text.fromInt(77777777)

let n6 = [Ashes.Text.fromInt(77777777), Ashes.Text.fromInt(77777777), Ashes.Text.fromInt(77777777)]

let noise = Ashes.Text.fromInt(Ashes.Text.byteLength(n1 + n2 + n3 + n4 + n5) + Ashes.Collection.List.length(n6))

match b with
    | Box { reader = reader } -> Ashes.IO.print(reader(0) + " " + usedThunk(0) + " " + noise)
