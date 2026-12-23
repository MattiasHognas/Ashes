// A function an async body calls returns before the body can suspend, so it keeps the ownership
// rules of ordinary code: the lists, texts and records it builds are released when it is called
// from a task that completes at once, from a suspending task before, between and after its awaits,
// from a race loser, from a task that is never run, and from ordinary code. Treated as coroutine
// code it left every list it built to nobody. Sizes 0, 1, 2 and 3,000.
// expect: 0,0,12,4,4,0|3,3,24,13,13,2|7,7,39,26,26,4|4515393,4515393,13555200,18036793,18036793,13893
import Ashes.IO
import Ashes.Task
import Ashes.Text
type Box =
    | Box(Str, List(Int))

let recursive build (n: Int) acc =
    if n == 0
    then acc
    else build(n - 1)(n :: acc)

let recursive names (n: Int) acc =
    if n == 0
    then acc
    else names(n - 1)("n" + Ashes.Text.fromInt(n) :: acc)

let recursive total xs (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let recursive lengths xs (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> lengths(rest)(acc + Ashes.Text.byteLength(x))

let box (n: Int) =
    []
    |> build(n)
    |> Box("b" + Ashes.Text.fromInt(n))

let pair (n: Int) = (names(n)([]), build(n)([]))

let work (n: Int) =
    total(build(n)([]))(0) + lengths(names(n)([]))(0)

let tick (n: Int) = async(n + 1)

let atOnce (n: Int) =
    n
    |> work
    |> async

let suspending (n: Int) =
    async(let a = work(n)
    in
        match await tick(a) with
            | Error(_e) -> -1
            | Ok(b) ->
                let c = work(n + 1)
                in
                    match await tick(b + c) with
                        | Error(_e) -> -2
                        | Ok(d) -> d + work(n + 2))

let holding (n: Int) (ms: Int) =
    async(let xs = build(n)([])
    in
        let ns = names(n)([])
        in
            let b = box(n)
            in
                let p = pair(n)
                in
                    match await Ashes.Task.sleep(ms) with
                        | Error(_e) -> -1
                        | Ok(_u) ->
                            let more = build(n + 1)([])
                            in
                                match await tick(lengths(ns)(0)) with
                                    | Error(_e) -> -2
                                    | Ok(u) ->
                                        match (b, p) with
                                            | (Box(tag, ys), (qs, zs)) -> u + total(xs)(0) + total(more)(0) + Ashes.Text.byteLength(tag) + total(ys)(0) + lengths(qs)(0) + total(zs)(0))

let show task =
    match Ashes.Task.run(task) with
        | Ok(v) -> Ashes.Text.fromInt(v)
        | Error(_e) -> "err"

let round (n: Int) =
    (let _never = holding(n)(0)
    in
        Ashes.Text.fromInt(work(n)) + "," + show(atOnce(n)) + "," + show(suspending(n)) + "," + show(holding(n)(0)) + "," + show(Ashes.Task.race([holding(n)(0), holding(n + 1)(40)])) + "," + Ashes.Text.fromInt(lengths(names(n)([]))(0)))

Ashes.IO.print(round(0) + "|" + round(1) + "|" + round(2) + "|" + round(3000))
