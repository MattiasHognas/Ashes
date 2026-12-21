// expect: 2 ba xy|dc
// A local let named like a top-level recursive function is another value: its calls are not specialized from the top-level body, whose types stay its own
let recursive count n xs =
    match xs with
        | [] -> n
        | _ :: rest -> count(n + 1)(rest)

let recursive join acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> join(acc + x)(rest)

let localCount unit =
    (let count left right = right + left
    in count("a")("b"))

let localJoin unit =
    (let join left right = right + left
    in join("c")("d"))

Ashes.IO.print(Ashes.Text.fromInt(count(0)([1, 2])) + " " + localCount(Unit) + " " + join("")(["x", "y"]) + "|" + localJoin(Unit))
