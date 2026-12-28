// expect: 0 4 4 6668 200000;k5x1k5x1;1000
// A step either goes on with the loop as it is, every third one, or conses a closure over a list onto
// the result of the function's own call. Runs of 0, 1, 2 and 2,500 steps, and 50,000 runs of one, are
// each called once they are made; the closures of a kept one are called after 1,000 further
// allocations.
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
            if n % 3 == 2
            then go(n - 1)(Some(s))
            else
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
    |> go(3)

let sizes =
    num(sizeOf(0)) + " " + num(sizeOf(1)) + " " + num(sizeOf(2)) + " " + num(sizeOf(2500)) + " " + num(repeat(50000)(0))

let noise = churn(1000)([])

Ashes.IO.print(sizes + ";" + spell(kept)("") + ";" + num(noise))
