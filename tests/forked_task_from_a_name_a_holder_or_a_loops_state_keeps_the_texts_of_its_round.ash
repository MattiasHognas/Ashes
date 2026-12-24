// A forked child outlives the round, the loop and every scope between the fork and the end of the
// body. It read the texts of a later round when the task had a name of its own before the fork: what it
// captured is its own now, a reference its frame holds. A task runs once: forked twice, both handles
// answer its result. It was put on the queue twice, and neither did.
// expect: name432|name43|name4|name|Ok 8|Ok 26295|Ok 5010309|round 5|round 5|round 7|Ok 9|Error lost f43|cl1|base,|clc1|cl,base,|Ok 0|once1|Ok 505|winner|Ok 6|Ok 9|end
import Ashes.IO
import Ashes.Task
import Ashes.Text
// out of a tuple, a list and a record, joined in the same round: 2 * (4 + 5 + 6) texts and a sum of them
// chosen by an if, the task itself a parameter of the loop, made in the round before
// joined in a later round and behind the loop
// a failing one, its text made in the round, by name and in place
// a closure and a list of the round
// one task forked twice runs once, and both handles answer its result
// the forking body loses a race, and one is still waiting when the run ends
type Job =
    | work: Task(Str, Int)
    | title: Str

let say text = Ashes.IO.write(text + "|")

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + joined(rest)

let run t =
    say(match Ashes.Task.run(t) with
        | Ok(n) -> "Ok " + Ashes.Text.fromInt(n)
        | Error(m) -> "Error " + m)

let got r =
    match r with
        | Ok(n) -> n
        | Error(_) -> -1000

// waits, reads its text, says it and answers its length; a loop below makes a text of its own each round
let child ms m =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> 0
        | Ok(_) ->
            let _s = say(m)
            in Ashes.Text.byteLength(m))

let quiet m =
    async(match await Ashes.Task.sleep(0) with
        | Error(_) -> 0
        | Ok(_) -> Ashes.Text.byteLength(m))

let failing m = Ashes.Task.fromResult(Error(m))

let pause ms value =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> value
        | Ok(_) -> value)

// bound to a name, never joined
let _r1 =
    (let recursive loop i text =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then Ashes.Text.byteLength(text)
                else
                    let job = child(i * 20)(text)
                    in
                        let _c = await Ashes.Task.fork(job)
                        in loop(i - 1)(text + Ashes.Text.fromInt(i))
    in
        let n = loop(4)("name")
        in
            match await Ashes.Task.sleep(200) with
                | Error(_) -> 0
                | Ok(_) -> n)
    |> async
    |> run

let _r2 =
    (let recursive loop i text sum =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then sum
                else
                    let both = (quiet(text), quiet(text + "x"))
                    in
                        let jobs = [quiet(text + "yy"), quiet(text)]
                        in
                            let job = Job(work = quiet(text + "zzz"), title = "t")
                            in
                                match (both, jobs) with
                                    | ((a, b), c :: _) ->
                                        match (await Ashes.Task.fork(a), await Ashes.Task.fork(b), await Ashes.Task.fork(c), await Ashes.Task.fork(job.work)) with
                                            | (Ok(ha), Ok(hb), Ok(hc), Ok(hd)) ->
                                                let a1 = got(await Ashes.Task.join(ha))
                                                in
                                                    let b1 = got(await Ashes.Task.join(hb))
                                                    in
                                                        let c1 = got(await Ashes.Task.join(hc))
                                                        in
                                                            let d1 = got(await Ashes.Task.join(hd))
                                                            in loop(i - 1)(text + "+")(sum + a1 + b1 * 10 + c1 * 100 + d1 * 1000)
                                            | _ -> -1
                                    | _ -> -2
    in loop(3)("four")(0))
    |> async
    |> run

let _r3 =
    (let recursive loop i text job sum =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then sum
                else
                    let next =
                        if i == 2
                        then quiet(text + "even")
                        else quiet(text)
                    in
                        match await Ashes.Task.fork(job) with
                            | Error(_) -> -1
                            | Ok(h) -> loop(i - 1)(text + "ab")(next)(sum * 100 + got(await Ashes.Task.join(h)))
    in
        loop(4)("t")(quiet("first"))(0))
    |> async
    |> run

let _r4 =
    (let recursive loop i text last =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> Error("no")
            | Ok(_) ->
                match last with
                    | Error(m) -> Error(m)
                    | Ok(h) ->
                        if i == 0
                        then Ok(h)
                        else
                            let n = got(await Ashes.Task.join(h))
                            in
                                let _s = say("round " + Ashes.Text.fromInt(n))
                                in
                                    let job = quiet(text + Ashes.Text.fromInt(i))
                                    in loop(i - 1)(text + "__")(await Ashes.Task.fork(job))
    in
        match await Ashes.Task.fork(quiet("start")) with
            | Error(_) -> -1
            | Ok(h) ->
                match loop(3)("late")(Ok(h)) with
                    | Error(_) -> -2
                    | Ok(k) -> got(await Ashes.Task.join(k)))
    |> async
    |> run

let _r5 =
    (let recursive loop i text =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then 0
                else
                    let job =
                        if i == 2
                        then failing("lost " + text)
                        else quiet(text)
                    in
                        let _c = await Ashes.Task.fork(job)
                        in loop(i - 1)(text + Ashes.Text.fromInt(i))
    in loop(4)("f"))
    |> async
    |> run

let applied f =
    async(match await Ashes.Task.sleep(5) with
        | Error(_) -> 0
        | Ok(_) ->
            let _s =
                1
                |> f
                |> say
            in 1)

let listed xs =
    async(match await Ashes.Task.sleep(15) with
        | Error(_) -> 0
        | Ok(_) ->
            let _s =
                xs
                |> joined
                |> say
            in 1)

let _r6 =
    (let recursive loop i text texts =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then 0
                else
                    let job =
                        applied(given (k) -> text + Ashes.Text.fromInt(k))
                    in
                        let other = listed(texts)
                        in
                            let _c = await Ashes.Task.fork(job)
                            in
                                let _d = await Ashes.Task.fork(other)
                                in
                                    match await Ashes.Task.sleep(30) with
                                        | Error(_) -> 0
                                        | Ok(_) -> loop(i - 1)(text + "c")(text :: texts)
    in
        let n = loop(2)("cl")(["base"])
        in got(await pause(60)(n)))
    |> async
    |> run

let _r7 =
    (let job = child(5)("once" + Ashes.Text.fromInt(1))
    in
        match await Ashes.Task.fork(job) with
            | Error(_) -> -1
            | Ok(h) ->
                match await Ashes.Task.fork(job) with
                    | Error(_) -> -2
                    | Ok(k) ->
                        let a = got(await Ashes.Task.join(h))
                        in
                            let b = got(await Ashes.Task.join(k))
                            in a * 100 + b)
    |> async
    |> run

let parent text =
    async(let recursive loop i t =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then 0
                else
                    let job = child(60000)(t)
                    in
                        let _c = await Ashes.Task.fork(job)
                        in loop(i - 1)(t + Ashes.Text.fromInt(i))
    in
        let _n = loop(3)(text)
        in got(await pause(60000)(0)))

let _r8 =
    (match await Ashes.Task.race([parent("lost" + Ashes.Text.fromInt(1)), child(20)("winner")]) with
        | Ok(n) -> n
        | Error(_) -> -1)
    |> async
    |> run

let _r9 =
    (let _u =
        "left" + Ashes.Text.fromInt(2)
        |> parent
        |> Ashes.Task.spawn
    in
        match await Ashes.Task.sleep(20) with
            | Ok(_) -> 9
            | Error(_) -> -1)
    |> async
    |> run

Ashes.IO.print("end")
