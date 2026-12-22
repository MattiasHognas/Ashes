// expect: used! r1r2r3 1000 r1r2r3 1000 c1c2c3 c1c2c3 c1 c1 0 1000 1003 1000
// A constrained curried function reading a top-level list, applied at concrete types: its first
// stage is a counted closure retaining the list, and the call dropped it, so every call kept the
// stage and the whole list. The result a string, an integer, a list holding the read list's own
// strings, and one of those strings itself, read after every call's stage is released and after
// 1,000 further allocations; 0, 1 and 1,000 calls.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let junk = churn(1000)([])

let recursive joined xs acc =
    match xs with
        | [] -> acc
        | f :: rest -> joined(rest)(acc + f(Ashes.Collection.List.length(junk) - 1000))

let recursive firsts xs acc =
    match xs with
        | [] -> acc
        | n :: rest ->
            firsts(rest)(if n == n
            then
                match junk with
                    | a :: b :: c :: _ -> [a, b, c]
                    | _ -> []
            else acc)

let recursive firstOf xs acc =
    match xs with
        | [] -> acc
        | n :: rest ->
            match junk with
                | a :: _ ->
                    if n == n
                    then firstOf(rest)(a)
                    else acc
                | [] -> acc

let tag (s: Str) (n: Int) = s + Ashes.Text.fromInt(n + 1)

let tags =
    [given (n) -> "r" + Ashes.Text.fromInt(n + 1), given (n) -> "r" + Ashes.Text.fromInt(n + 2), given (n) -> "r" + Ashes.Text.fromInt(n + 3)]

let counts =
    [given (n) -> n + 400, given (n) -> n + 600]

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else loop(i - 1)(acc + joined(counts)(0) - 999)

let recursive concat (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> concat(rest)(acc + x)

let once =
    joined(tags)("") + " " + Ashes.Text.fromInt(joined(counts)(0)) + " " + joined(tags)("") + " " + Ashes.Text.fromInt(joined(counts)(0))

let list = firsts([1])([])

let again = firsts([2, 3])([])

let name = firstOf([1])("none")

let other = firstOf([1, 2])("none")

let looped =
    Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1000)(0)) + " " + Ashes.Text.fromInt(loop(3)(1000))

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(0) + " " + once + " " + concat(list)("") + " " + concat(again)("") + " " + name + " " + other + " " + looped + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
