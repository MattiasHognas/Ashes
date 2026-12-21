// expect: 5 2000 a1c,a1a1,a1b,a1a1 1000
// The comparison operand variants beside a used declining helper.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let usedLength = Ashes.Text.byteLength(usedThunk(0) + "")

type Pair =
    | Pair(Str, Str)

type Rec =
    | label: Str
    | other: Str

let recursive countSame (name: Str) (items: List(Str)) (acc: Int) =
    match items with
        | [] -> acc
        | item :: rest ->
            if Some(item) == Some(name) && [name] != [] && Some((name, item)) != None
            then countSame(name)(rest)(acc + 1)
            else countSame(name)(rest)(acc)

let recursive keepAll (name: Str) (items: List(Str)) (kept: List(Str)) =
    match items with
        | [] -> kept
        | item :: rest ->
            if (name, item) != (item, name) || [(name, 1)] == [(item, 1)]
            then keepAll(name)(rest)(name + item :: kept)
            else keepAll(name)(rest)(kept)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive many i acc =
    if i == 0
    then acc
    else many(i - 1)(acc + countSame("k" + Ashes.Text.fromInt(i % 3))(["k0", "k1", "k2", "k" + Ashes.Text.fromInt(i % 3)])(0))

let n = many(1000)(0)

let kept = keepAll("a" + Ashes.Text.fromInt(1))(["a1", "b", "a" + Ashes.Text.fromInt(1), "c"])([])

let junk = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(usedLength) + " " + Ashes.Text.fromInt(n) + " " + Ashes.Text.join(",")(kept) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
