// The closure in Some reads an arena copy of ys and conses onto it; 1 cell stays live at exit (a leak).
// expect: front1,x,item1,item2,item3,0
let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("item" + Ashes.Text.fromInt(n) :: acc)

let push (xs: List(Str)) = "front" + Ashes.Text.fromInt(1) :: xs

let recursive joinAll (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | h :: t -> joinAll(t)(acc + h + ",")

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz"))

let thunk f x =
    given (_u) -> f(x)

let mkMaybe (n: Int) =
    (let ys = build(n)([])
    in
        Some(given (name: Str) -> push(name :: ys)))

let kept =
    match mkMaybe(3) with
        | Some(g) -> g("x")
        | None -> []

let spent = noise(1000)(0)

Ashes.IO.print(joinAll(kept)("") + Ashes.Text.fromInt(spent - spent))
