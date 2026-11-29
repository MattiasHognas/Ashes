// expect: [1, 2, 3]|[[1, 2, 3], [1, 2, 3]]|alpha!|true|1000
// A borrowing trait method applied to a fresh call result (`show(build(3))`) leaves the argument
// dead once it returns when its result cannot hold any part of it: a string result beside a list
// of integers, or a Bool. The argument is released, and the shown strings are read after 1000 more
// lists are built. A Show of a wrapper that returns the very string it wraps keeps its argument.
type Name =
    | Name(Str)

implement Show(Name) =
    | show =
        given (value) ->
            match value with
                | Name(text) -> text

let recursive build (n: Int) xs =
    if n == 0
    then xs
    else build(n - 1)(n :: xs)

let recursive pairOf (n: Int) xs ys =
    if n == 0
    then [xs, ys]
    else pairOf(n - 1)(n :: xs)(n :: ys)

let named (text: Str) = Name(text + "!")

let recursive noise n acc =
    if n == 0
    then acc
    else noise(n - 1)(build(3)([]) :: acc)

let recursive count xs =
    match xs with
        | [] -> 0
        | _ :: rest -> 1 + count(rest)

let shown =
    []
    |> build(3)
    |> Ashes.Trait.Show.show

let pairs =
    []
    |> pairOf(3)([])
    |> Ashes.Trait.Show.show

let wrapped =
    "alpha"
    |> named
    |> Ashes.Trait.Show.show

let same = build(2)([]) == build(2)([])

let filler =
    []
    |> noise(1000)
    |> count

Ashes.IO.print(shown + "|" + pairs + "|" + wrapped + "|" + Ashes.Trait.Show.show(same) + "|" + Ashes.Text.fromInt(filler))
