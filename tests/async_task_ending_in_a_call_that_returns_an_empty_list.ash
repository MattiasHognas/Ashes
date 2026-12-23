// A suspending task whose body ends in a list a call returned copies the list into its region and
// releases the reference-counted one. The empty list has no cell to release: the task of size 0
// ended the program with a segmentation fault. Sizes 0, 1, 2 and 100,000, each read after 1,000
// further allocations.
// expect: 0,0,0,0/1,1,1,1/3,3,3,3/5000050000,5000050000,5000050000,5000050000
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

let tick (n: Int) = async(n + 1)

let afterAwait (n: Int) =
    async(let _t = await tick(n)
    in build(n)([]))

let letBound (n: Int) =
    async(let xs = build(n)([])
    in
        let _t = await tick(n)
        in xs)

let letBoundArm (n: Int) =
    async(let xs = build(n)([])
    in
        match await tick(n) with
            | Error(_e) -> []
            | Ok(_t) -> xs)

let callArm (n: Int) =
    async(match await tick(n) with
        | Error(_e) -> []
        | Ok(_t) -> build(n)([]))

let sum task =
    match Ashes.Task.run(task) with
        | Error(_e) -> "err"
        | Ok(xs) ->
            let scratch =
                total(build(1000)([]))(0)
            in Ashes.Text.fromInt(total(xs)(0) + scratch - 500500)

let round (n: Int) =
    sum(afterAwait(n)) + "," + sum(letBound(n)) + "," + sum(letBoundArm(n)) + "," + sum(callArm(n))

Ashes.IO.print(round(0) + "/" + round(1) + "/" + round(2) + "/" + round(100000))
