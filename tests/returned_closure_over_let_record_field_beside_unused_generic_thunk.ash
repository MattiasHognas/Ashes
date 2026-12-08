// expect: p3item1w0
let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("item" + Ashes.Text.fromInt(n) :: acc)

let firstOf (xs: List(Str)) =
    match xs with
        | [] -> "none"
        | head :: _ -> head

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let thunk f x =
    given (_u) -> f(x)

type Person =
    | name: Str
    | tags: List(Str)

let mkGreeter (n: Int) =
    (let p = Person(name = "p" + Ashes.Text.fromInt(n), tags = build(n)([]))
    in
        given (word: Str) -> p.name + firstOf(p.tags) + word)

let g = mkGreeter(3)

let spent = noise(1000)(0)

Ashes.IO.print(g("w") + Ashes.Text.fromInt(spent - spent))
