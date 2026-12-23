// expect: |w1 w2 w3 w4 w5|w10w11 w21w20 w30w31 w41w40|boom boom n(w7) n(w8)s:w9 |w50w51 w61 afterw2w20w21w201w200w1w10w11w101w100
import Ashes.IO
import Ashes.Task
import Ashes.Text
let label (i: Int) = "w" + Ashes.Text.fromInt(i)

let slow (i: Int) (ms: Int) =
    async(match await Ashes.Task.sleep(ms) with
        | Error(e) -> "sleep failed " + e
        | Ok(_u) -> label(i))

let quick (i: Int) =
    i
    |> label
    |> async

let failing (ms: Int) =
    async(match await Ashes.Task.all([Ashes.Task.sleep(ms), Ashes.Task.fromResult(Error("boom"))]) with
        | Error(e) -> e
        | Ok(_us) -> "no failure")

let joined h =
    async(match await Ashes.Task.join(h) with
        | Error(e) -> "join failed " + e
        | Ok(v) -> v)

let one child (nap: Int) =
    async(match await Ashes.Task.fork(child) with
        | Error(e) -> "fork failed " + e
        | Ok(h) ->
            match await Ashes.Task.sleep(nap) with
                | Error(e) -> "nap failed " + e
                | Ok(_u) ->
                    match await Ashes.Task.join(h) with
                        | Error(e) -> "join failed " + e
                        | Ok(v) -> v)

let atOnce child =
    async(match await Ashes.Task.fork(child) with
        | Error(e) -> "fork failed " + e
        | Ok(h) ->
            match await Ashes.Task.join(h) with
                | Error(e) -> "join failed " + e
                | Ok(v) -> v)

let inOrder (i: Int) (msA: Int) (msB: Int) =
    async(match await Ashes.Task.fork(slow(i)(msA)) with
        | Error(e) -> "fork failed " + e
        | Ok(a) ->
            match await Ashes.Task.fork(slow(i + 1)(msB)) with
                | Error(e) -> "fork failed " + e
                | Ok(b) ->
                    match await Ashes.Task.join(a) with
                        | Error(e) -> "join failed " + e
                        | Ok(x) ->
                            match await Ashes.Task.join(b) with
                                | Error(e) -> "join failed " + e
                                | Ok(y) -> x + y)

let reversed (i: Int) (msA: Int) (msB: Int) =
    async(match await Ashes.Task.fork(slow(i)(msA)) with
        | Error(e) -> "fork failed " + e
        | Ok(a) ->
            match await Ashes.Task.fork(slow(i + 1)(msB)) with
                | Error(e) -> "fork failed " + e
                | Ok(b) ->
                    match await Ashes.Task.join(b) with
                        | Error(e) -> "join failed " + e
                        | Ok(y) ->
                            match await Ashes.Task.join(a) with
                                | Error(e) -> "join failed " + e
                                | Ok(x) -> y + x)

let nested (i: Int) =
    async(match await atOnce(slow(i)(8)) with
        | Error(e) -> "nested failed " + e
        | Ok(v) -> "n(" + v + ")")

let recursive concat (xs: List(Str)) =
    match xs with
        | [] -> ""
        | x :: rest -> x + concat(rest)

let inAll (i: Int) =
    async(match await Ashes.Task.fork(slow(i)(12)) with
        | Error(e) -> "fork failed " + e
        | Ok(a) ->
            match await Ashes.Task.fork(slow(i + 1)(3)) with
                | Error(e) -> "fork failed " + e
                | Ok(b) ->
                    match await Ashes.Task.all([Ashes.Task.join(a), Ashes.Task.join(b)]) with
                        | Error(e) -> "all failed " + e
                        | Ok(vs) -> concat(vs))

let inRace (i: Int) =
    async(match await Ashes.Task.fork(slow(i)(40)) with
        | Error(e) -> "fork failed " + e
        | Ok(a) ->
            match await Ashes.Task.fork(slow(i + 1)(3)) with
                | Error(e) -> "fork failed " + e
                | Ok(b) ->
                    match await Ashes.Task.race([Ashes.Task.join(a), Ashes.Task.join(b)]) with
                        | Error(e) -> "race failed " + e
                        | Ok(v) -> v)

let spawned (i: Int) =
    async(let _s =
        (match await atOnce(slow(i)(5)) with
            | Error(e) -> Ashes.IO.write("spawn failed " + e)
            | Ok(v) -> Ashes.IO.write("s:" + v + " "))
        |> async
        |> Ashes.Task.spawn
    in
        match await Ashes.Task.sleep(40) with
            | Error(e) -> "nap failed " + e
            | Ok(_u) -> "after")

let shown task =
    match Ashes.Task.run(task) with
        | Ok(v) -> v
        | Error(e) -> "E:" + e

let recursive rounds (n: Int) (acc: Str) =
    if n == 0
    then acc
    else
        rounds(n - 1)(acc + shown(1
        |> slow(n)
        |> atOnce) + shown(inOrder(n * 10)(1)(2)) + shown(reversed(n * 100)(2)(1)))

let _p1 =
    Ashes.IO.write("|" + shown(20
    |> slow(1)
    |> atOnce) + " " + shown(one(slow(2)(5))(30)) + " " + shown(one(slow(3)(30))(10)) + " " + shown(4
    |> quick
    |> atOnce) + " " + shown(one(quick(5))(5)))

let _p2 =
    Ashes.IO.write("|" + shown(inOrder(10)(5)(20)) + " " + shown(reversed(20)(5)(20)) + " " + shown(inOrder(30)(20)(5)) + " " + shown(reversed(40)(20)(5)))

let _p3 =
    Ashes.IO.write("|" + shown(10
    |> failing
    |> atOnce) + " " + shown(one(failing(3))(20)) + " " + shown(7
    |> nested
    |> atOnce) + " " + shown(one(nested(8))(40)))

let _p4 =
    Ashes.IO.write("|" + shown(inAll(50)) + " " + shown(inRace(60)) + " " + shown(spawned(9)))

""
|> rounds(2)
|> Ashes.IO.print
