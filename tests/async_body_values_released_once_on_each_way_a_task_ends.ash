// A suspending task body follows the ownership contract of ordinary code: a call's result sits in
// an owned slot of the body, released once however the task ends. Each round runs tasks that end
// normally with a list, a list of texts and a record built over values bound before an await, a
// task taking the path after an awaited Error, an async loop, a race whose loser is cancelled
// while it holds a list, texts and a record, a spawned task that is reaped, and a task that is
// never run. Every result is kept and read after 1,000 further allocations. Sizes 0, 1, 2 and 300.
// expect: 0,2,b0L0,2,boomL0L0,0,0,2,ok,500500|3,4,b1L3,3,boomL1L1,4,2,6,ok,500500|7,6,b2L7,5,boomL2L3,10,4,12,ok,500500|45750,1096,b300L45750,45152,boomL300L45150,90900,1094,91396,ok,500500
import Ashes.IO
import Ashes.Task
import Ashes.Text
import Ashes.Collection.List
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

let push (x: Int) xs = x * 2 :: xs

let label (n: Int) = "L" + Ashes.Text.fromInt(n)

let noise (n: Int) =
    total(build(n)([]))(0)

let tick (n: Int) = async(n + 1)

let listTask (n: Int) =
    async(let xs = build(n)([])
    in
        match await tick(n) with
            | Error(_e) -> []
            | Ok(_t) -> push(n)(xs))

let namesTask (n: Int) =
    async(let ns = names(n)([])
    in
        match await tick(n) with
            | Error(_e) -> ns
            | Ok(t) -> label(t) :: ns)

let boxTask (n: Int) =
    async(let b = box(n)
    in
        match await listTask(n) with
            | Error(_e) -> b
            | Ok(xs) ->
                match b with
                    | Box(tag, ys) ->
                        ys
                        |> push(1)
                        |> Box(tag + label(total(xs)(0))))

let failing (n: Int) =
    async(let xs = build(n)([])
    in
        match await Ashes.Task.fromResult(Error("boom" + label(n))) with
            | Error(e) ->
                e + label(total(xs)(0))
            | Ok(u) -> u)

let looped (n: Int) =
    async(let recursive go (i: Int) acc tags =
        if i == 0
        then (acc, tags)
        else
            match await tick(i) with
                | Error(_e) -> (acc, tags)
                | Ok(t) ->
                    go(i - 1)(push(t)(acc))(label(t) :: tags)
    in go(n)([])([]))

let sleeper (n: Int) (ms: Int) =
    async(let xs = build(n)([])
    in
        let ns = names(n)([])
        in
            let b = box(n)
            in
                match await Ashes.Task.sleep(ms) with
                    | Error(_e) -> -1
                    | Ok(_u) ->
                        match b with
                            | Box(tag, ys) -> total(xs)(0) + lengths(ns)(0) + Ashes.Text.byteLength(tag) + total(ys)(0))

let showInt task =
    match Ashes.Task.run(task) with
        | Ok(v) -> Ashes.Text.fromInt(v)
        | Error(e) -> "err:" + e

let reaped (n: Int) =
    (let _handle =
        0
        |> sleeper(n)
        |> Ashes.Task.spawn
    in
        match await Ashes.Task.sleep(5) with
            | Ok(_u) -> "ok"
            | Error(_e) -> "err")

let round (n: Int) =
    (let xs =
        match n
        |> listTask
        |> Ashes.Task.run with
            | Ok(v) -> v
            | Error(_e) -> []
    in
        let ns =
            match n
            |> namesTask
            |> Ashes.Task.run with
                | Ok(v) -> v
                | Error(_e) -> []
        in
            let b =
                match n
                |> boxTask
                |> Ashes.Task.run with
                    | Ok(v) -> v
                    | Error(_e) -> Box("none")([])
            in
                let f =
                    match n
                    |> failing
                    |> Ashes.Task.run with
                        | Ok(v) -> v
                        | Error(e) -> "E:" + e
                in
                    let lp =
                        match n
                        |> looped
                        |> Ashes.Task.run with
                            | Ok(v) -> v
                            | Error(_e) -> ([], [])
                    in
                        let raced =
                            [sleeper(n)(0), sleeper(n + 1)(40)]
                            |> Ashes.Task.race
                            |> showInt
                        in
                            let _never = sleeper(n)(0)
                            in
                                let scratch = noise(1000)
                                in
                                    match (b, lp) with
                                        | (Box(tag, ys), (acc, tags)) ->
                                            Ashes.Text.fromInt(total(xs)(0)) + "," + Ashes.Text.fromInt(lengths(ns)(0)) + "," + tag + "," + Ashes.Text.fromInt(total(ys)(0)) + "," + f + "," + Ashes.Text.fromInt(total(acc)(0)) + "," + Ashes.Text.fromInt(lengths(tags)(0)) + "," + raced + "," + reaped(n) + "," + Ashes.Text.fromInt(scratch))

Ashes.IO.print(round(0) + "|" + round(1) + "|" + round(2) + "|" + round(300))
