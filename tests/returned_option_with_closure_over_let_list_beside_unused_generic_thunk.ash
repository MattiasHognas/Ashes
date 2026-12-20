// expect: item1x0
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

let mkMaybe (n: Int) =
    (let ys = build(n)([])
    in
        Some(given (name: Str) -> firstOf(ys) + name))

let spent = noise(1000)(0)

match mkMaybe(3) with
    | Some(g) -> Ashes.IO.print(g("x") + Ashes.Text.fromInt(spent - spent))
    | None -> Ashes.IO.print("none")
