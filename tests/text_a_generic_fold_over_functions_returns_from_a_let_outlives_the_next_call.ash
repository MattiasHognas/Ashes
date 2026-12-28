// expect: a1b1a2b2 [a3b3] a4b4a5b5 a6b6|a7b7 6 a1.a2. xa8b8 9,8|7,6 pair:a1b1 ok
// A generic function folds a list of functions into a text. A call of it at known types runs a copy
// made for them and asks for the text in the arena, but took the answer for a counted one: a function
// returning it from a `let` reset its arena under the text, and the next call wrote over it
// (`a2b2a2b2`), or the program crashed. The text is returned directly, through a name, wrapped,
// by a function with annotated types, read inside a loop, kept in a list, piped, and beside a fold
// into a list and one into a pair.
let recursive join fs acc =
    match fs with
        | [] -> acc
        | f :: rest -> join(rest)(acc + f(1))

let recursive joinTyped (fs: List(Int -> Str)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> joinTyped(rest)(acc + f(1))

let words v =
    (let a = "a" + Ashes.Text.fromInt(v)
    in
        let b = "b" + Ashes.Text.fromInt(v)
        in
            join([given (x) -> a, given (x) -> b])(""))

let named v =
    (let a = "a" + Ashes.Text.fromInt(v)
    in
        let b = "b" + Ashes.Text.fromInt(v)
        in
            let r =
                join([given (x) -> a, given (x) -> b])("")
            in r)

let wrapped v =
    (let a = "a" + Ashes.Text.fromInt(v)
    in
        let b = "b" + Ashes.Text.fromInt(v)
        in
            "[" + join([given (x) -> a, given (x) -> b])("") + "]")

let typed v =
    (let a = "a" + Ashes.Text.fromInt(v)
    in
        let b = "b" + Ashes.Text.fromInt(v)
        in
            joinTyped([given (x) -> a, given (x) -> b])(""))

let piped v =
    (let a = "a" + Ashes.Text.fromInt(v)
    in
        let b = "b" + Ashes.Text.fromInt(v)
        in
            "x" |> join([given (x) -> a, given (x) -> b]))

let recursive looped n acc =
    if n == 3
    then acc
    else
        let a = "a" + Ashes.Text.fromInt(n)
        in
            looped(n + 1)(join([given (x) -> acc, given (x) -> a])("") + ".")

let recursive gather fs acc =
    match fs with
        | [] -> acc
        | f :: rest -> gather(rest)(f(1) + 0 :: acc)

let numbers v =
    (let t = Ashes.Text.fromInt(v + 1000)
    in
        gather([given (x) -> Ashes.Text.byteLength(t) + v, given (x) -> Ashes.Text.byteLength(t) + v + x])([]))

let pairOf v =
    (let a = "a" + Ashes.Text.fromInt(v)
    in
        let b = "b" + Ashes.Text.fromInt(v)
        in
            ("pair", join([given (x) -> a, given (x) -> b])("")))

let recursive total n acc =
    if n == 0
    then acc
    else
        total(n - 1)(acc + Ashes.Text.byteLength(words(n - n + 1)))

let showNumbers xs =
    xs
    |> Ashes.Collection.List.map(given (x) -> Ashes.Text.fromInt(x))
    |> Ashes.Text.join(",")

let kept = [named(6), named(7)]

let shown = Ashes.Text.join("|")(kept)

let first = numbers(4)

let second = numbers(2)

let showPair p =
    match p with
        | (l, r) -> l + ":" + r

let pair1 = pairOf(1)

let pair2 = pairOf(2)

let done =
    if total(500)(0) == 2000
    then "ok"
    else "wrong"

Ashes.IO.print(words(1) + words(2) + " " + wrapped(3) + " " + typed(4) + typed(5) + " " + shown + " " + Ashes.Text.fromInt(Ashes.Text.byteLength(words(1) + "zz")) + " " + looped(1)("") + " " + piped(8) + " " + showNumbers(first) + "|" + showNumbers(second) + " " + showPair(pair1) + " " + done)
