// expect: 7 13 10 16 5 14 12 word3word2word1.
// A function whose local function calls a library function by its qualified name, and reads a value
// around it, is called in the argument of a loop's tail call. The body stays where it is declared:
// inside the local function the library function is in no scope of that argument.
let outer k =
    (let size s = Ashes.Text.length(s) + k
    in size("ab"))

let literal k =
    (let size =
        given (s: Str) -> k + Ashes.Text.length(s)
    in size("abcd"))

let listed k =
    (let count xs = Ashes.Collection.List.length(xs) + k
    in count([k, k, k]))

let twice k =
    (let size s = Ashes.Text.length(s)
    in
        let both a b = size(a) + size(b) + k
        in both("ab")("abc"))

let handed k =
    (let sizes = Ashes.Collection.List.map(Ashes.Text.length)(["a", "bc"])
    in k + Ashes.Collection.List.length(sizes))

let named (i: Int) (rest: Str) =
    (let shown (s: Str) = Ashes.Text.fromInt(Ashes.Text.length(s) + i - 1)
    in rest + "word" + shown("a"))

let recursive loop f i a =
    if i == 0
    then a
    else
        a
        |> f
        |> loop(f)(i - 1)

let recursive outers i a =
    if i == 0
    then a
    else
        a
        |> outer
        |> outers(i - 1)

let recursive literals i a =
    match i with
        | 0 -> a
        | _ ->
            a
            |> literal
            |> literals(i - 1)

let recursive lists i a =
    if i == 0
    then a
    else
        a
        |> listed
        |> lists(i - 1)

let recursive twices i a =
    if i == 0
    then a
    else
        a
        |> twice
        |> twices(i - 1)

let recursive handeds i a =
    if i == 0
    then a
    else
        a
        |> handed
        |> handeds(i - 1)

let recursive names i acc =
    if i == 0
    then acc
    else
        acc
        |> named(i)
        |> names(i - 1)

let show n = Ashes.Text.fromInt(n)

Ashes.IO.print(show(outers(3)(1)) + " " + show(literals(3)(1)) + " " + show(lists(3)(1)) + " " + show(twices(3)(1)) + " " + show(handeds(2)(1)) + " " + show(loop(literal)(3)(2)) + " " + show(loop(outer)(5)(2)) + " " + names(3)("") + ".")
