// expect: 57 54 54 12
// A loop answers a pair of closures, matched out of the pair it makes of a new closure and a
// parameter. Its type leaves nothing open. The closures read lists that a function over another
// top-level function counts, and are applied after the call and after a second call of the loop.
let recursive goSize acc rest =
    match rest with
        | [] -> acc
        | _ :: tail -> goSize(acc + 1)(tail)

let size xs = goSize(0)(xs)

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)("b" + Ashes.Text.fromInt(i) :: acc)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (x: Int) -> x + size(xs))

let recursive called (n: Int) (sum: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 4)
        in (c, b)
    in
        match t with
            | (f, g) ->
                if n <= 0
                then (f, g)
                else called(n - 1)(sum + f(1) + g(sum % 3))(b)(a))

let run (n: Int) =
    (let shared = mk(4)
    in
        let p =
            1
            |> mk
            |> called(n)(0)(shared)
        in
            let q =
                1
                |> mk
                |> called(n)(0)(shared)
            in
                match p with
                    | (f, g) -> f(1) * 10 + g(1) + shared(1))

Ashes.IO.print(Ashes.Text.fromInt(run(1) + run(2) + run(3)) + " " + Ashes.Text.fromInt(run(4) + run(5) + run(6)) + " " + Ashes.Text.fromInt(run(300) + run(301) + run(302)) + " " + Ashes.Text.fromInt([]
|> build(12)
|> size))
