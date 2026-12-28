// expect: 0 4 8 8000 200000;k5x1k5x1;1000
// Each step conses a closure over a list onto the result of the function's own call, which is handed
// the same list. Lists of 0, 1, 2 and 2,000 closures, and 50,000 lists of one, are each called once
// they are made, and the closures of a kept one are called after 1,000 further allocations.
let num (n: Int) = Ashes.Text.fromInt(n)

let recursive size (xs: List(Int -> Str)) acc =
    match xs with
        | [] -> acc
        | x :: rest ->
            size(rest)(acc + Ashes.Text.byteLength(x(1)))

let recursive spell (xs: List(Int -> Str)) acc =
    match xs with
        | [] -> acc
        | x :: rest -> spell(rest)(acc + x(1))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let mk (n: Int) = ["k" + num(n % 10), "x"]

let recursive go (n: Int) (known: Maybe(List(Str))) =
    if n == 0
    then []
    else
        let s =
            match known with
                | Some(f) -> f
                | None -> mk(n)
        in
            (given (u: Int) -> Ashes.Text.join("")(s) + num(u)) :: go(n - 1)(Some(s))

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        repeat(n - 1)(acc + size(go(1)(None))(0))

let sizeOf n =
    size(go(n)(None))(0)

let kept =
    5
    |> mk
    |> Some
    |> go(2)

let sizes =
    num(sizeOf(0)) + " " + num(sizeOf(1)) + " " + num(sizeOf(2)) + " " + num(sizeOf(2000)) + " " + num(repeat(50000)(0))

let noise = churn(1000)([])

Ashes.IO.print(sizes + ";" + spell(kept)("") + ";" + num(noise))
