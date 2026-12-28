// expect: 123 123 1234 12345 123 12 123 12 121212 left 6 3-2-1
import Ashes.IO
import Ashes.Collection.List
import Ashes.Text
type Point =
    | first: Int
    | second: Str
    | third: List(Int)

type Holder =
    | Holder(Int, List(Str))
    | Nothing

let say (n: Int) =
    (let _ =
        n
        |> Ashes.Text.fromInt
        |> Ashes.IO.write
    in n)

let sayText (n: Int) =
    "text " + Ashes.Text.fromInt(say(n))

let twice f (n: Int) = [f(n), f(n + 1)]

let recursive rounds (n: Int) (kept: List(List(Str))) =
    if n == 0
    then kept
    else rounds(n - 1)([sayText(1), "fixed", sayText(2)] :: kept)

let gap (u: Unit) = Ashes.IO.write(" ")

// Plain integers, texts built in place, a nested literal and a value inside a constructor.
let numbers = [say(1), say(2), say(3)]

let g1 = gap(Unit)

let texts = [sayText(1), sayText(2), sayText(3)]

let g2 = gap(Unit)

let nested = [[say(1), say(2)], [say(3), say(4)]]

let g3 = gap(Unit)

let held =
    [Holder(say(1))([sayText(2), sayText(3)]), Nothing, Holder(say(4))([sayText(5)])]

let g4 = gap(Unit)

// Record fields written in another order than the type declares them.
let point = Point(third = [say(1)], first = say(2), second = sayText(3))

let g5 = gap(Unit)

let moved = point with third = [say(1)], first = say(2)

let g6 = gap(Unit)

// Through a function that calls its parameter, and through a list function.
let called = twice(say)(1)

let mapped = Ashes.Collection.List.map(say)([3])

let g7 = gap(Unit)

let closures =
    [let _ = say(1)
    in
        given (k: Int) -> k + 1, let _ = say(2)
    in
        given (k: Int) -> k + 2]

let g8 = gap(Unit)

let loops = rounds(3)([])

let g9 = gap(Unit)

let failing (n: Int) =
    match [n, let _ = Ashes.IO.write("left")
    in n + 1] with
        | a :: b :: _ -> a + b
        | _ -> 0

let shown = failing(1)

let g10 = gap(Unit)

let sum =
    Ashes.Collection.List.foldLeft(given (a: Int) ->
        given (b: Int) -> a + b)(0)(numbers)

let texted = Ashes.IO.write(Ashes.Text.fromInt(sum) + " ")

let counts = [Ashes.Collection.List.length(texts), Ashes.Collection.List.length(nested), Ashes.Collection.List.length(called) - 1]

counts
|> Ashes.Collection.List.map(given (n: Int) -> Ashes.Text.fromInt(n))
|> Ashes.Text.join("-")
|> Ashes.IO.print
