// A suspending task returning a cell a call put in front of a let-bound list: the region copy of
// the result copies every cell, so the reference-counted list behind it is released cell by cell.
// Releasing the first cell only left the let's list to nobody, one cell per element. Sizes 0, 1, 2
// and 100,000, each read after 1,000 further allocations.
// expect: 0/3/7/5000250000
import Ashes.IO
import Ashes.Task
import Ashes.Text
let recursive build (n: Int) acc =
    if n == 0
    then acc
    else build(n - 1)(n :: acc)

let recursive total xs (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let push (x: Int) xs = x * 2 :: xs

let tick (n: Int) = async(n + 1)

let listTask (n: Int) =
    async(let xs = build(n)([])
    in
        let _t = await tick(n)
        in push(n)(xs))

let round (n: Int) =
    match n
    |> listTask
    |> Ashes.Task.run with
        | Error(_e) -> "err"
        | Ok(xs) ->
            let scratch =
                total(build(1000)([]))(0)
            in Ashes.Text.fromInt(total(xs)(0) + scratch - 500500)

Ashes.IO.print(round(0) + "/" + round(1) + "/" + round(2) + "/" + round(100000))
