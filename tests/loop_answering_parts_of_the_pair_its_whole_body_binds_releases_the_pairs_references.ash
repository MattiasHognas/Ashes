// expect: 8-25
// A loop's whole body is a let binding a pair of a new closure and one of its parameters, and the
// loop swaps its two closure parameters each round. The exit answers the closures of the pair, and
// the reference the pair took to the parameter is given back there. The caller reads one of the
// parameters again after two such calls.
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

let recursive swapped (n: Int) (sum: Int) (a: Int -> Int) (b: Int -> Int) =
    (let t =
        let c = mk(n % 4)
        in (c, b)
    in
        match t with
            | (f, g) ->
                if n <= 0
                then (f, g)
                else swapped(n - 1)(sum + f(1) + g(sum % 3))(b)(a))

let run (n: Int) =
    (let shared = mk(4)
    in
        let first =
            n
            |> mk
            |> swapped(n)(0)(shared)
        in
            let second =
                n
                |> mk
                |> swapped(n + 1)(0)(shared)
            in
                match first with
                    | (f, g) ->
                        match second with
                            | (_, h) -> f(1) * 10 + g(1) + shared(0) - h(3) + n * 10)

Ashes.IO.print(Ashes.Text.fromInt(run(0)) + "-" + Ashes.Text.fromInt(run(1)))
