// The child of a fork in an async loop belongs to the nearest async body around the call of the loop:
// it lives until that body ends, its error becomes the body's result in the order of the forks, and a
// handle the loop answers is joined behind the loop. A fork nothing awaits counts like any other, in a
// body without an await as well, where the child's memory was given back at once.
// expect: Ok 21|Error failed inner2|Ok 10|Error failed one|Error round 3|Error later|Ok 7|Ok 33|Ok 100|Ok 200|spawned 7|Ok 300|Error unawaited|Error unawaited 2|end
import Ashes.IO
import Ashes.Task
import Ashes.Text
let say text = Ashes.IO.write(text + "|")

// one loop called twice, the first failing child wins over the later one
// a child forked before the loop, in each round, and after it: fork order decides
// still waiting when the body ends: cancelled, its error never happens
// a handle the loop answers is joined behind the loop
// the nearest async around the call owns the child, the outer one goes on
// an explicit scope around the loop
// in a detached task
// a fork nothing waits for, in a body without an await and in a loop
type Point =
    | x: Int
    | name: Str

let child ok m =
    async(match await Ashes.Task.sleep(0) with
        | Error(_) -> m
        | Ok(_) ->
            let _c =
                if ok
                then Error("none")
                else
                    await Ashes.Task.fork(Ashes.Task.fromResult(Error("failed " + m)))
            in m + "!")

let show text t =
    say(match Ashes.Task.run(t) with
        | Ok(v) -> "Ok " + text(v)
        | Error(m) -> "Error " + m)

let number t =
    show(given (n) -> Ashes.Text.fromInt(n))(t)

let failing m = Ashes.Task.fromResult(Error(m))

// a loop in a loop, the inner one forks; the inner one runs three times
let nested ok =
    async(let recursive outer j sum =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                let recursive inner i =
                    match await Ashes.Task.sleep(0) with
                        | Error(_) -> 0
                        | Ok(_) ->
                            if i == 0
                            then
                                let _c =
                                    await Ashes.Task.fork(child(ok)("inner" + Ashes.Text.fromInt(j)))
                                in 7
                            else inner(i - 1)
                in
                    let n = inner(2)
                    in
                        if j == 0
                        then sum + n
                        else outer(j - 1)(sum + n)
    in outer(2)(0))

let _r1 =
    true
    |> nested
    |> number

let _r2 =
    false
    |> nested
    |> number

let twice ok =
    async(let recursive loop i name =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then
                    let _c =
                        await Ashes.Task.fork(child(ok)(name))
                    in 5
                else loop(i - 1)(name)
    in
        let a = loop(1)("one")
        in
            let b = loop(2)("two")
            in a + b)

let _r3 =
    true
    |> twice
    |> number

let _r4 =
    false
    |> twice
    |> number

let _r5 =
    (let recursive loop i =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then 7
                else
                    let _c =
                        await Ashes.Task.fork(failing("round " + Ashes.Text.fromInt(i)))
                    in loop(i - 1)
    in
        let _p =
            await Ashes.Task.fork(async(1))
        in
            let n = loop(3)
            in
                let _q =
                    await Ashes.Task.fork(failing("after"))
                in n)
    |> async
    |> number

let _r6 =
    (let recursive loop i =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then
                    let _c =
                        await Ashes.Task.fork(async(match await Ashes.Task.sleep(5) with
                            | Error(_) -> 0
                            | Ok(_) ->
                                let _d =
                                    await Ashes.Task.fork(failing("later"))
                                in 1))
                    in 7
                else loop(i - 1)
    in
        let n = loop(2)
        in
            match await Ashes.Task.sleep(60) with
                | Error(_) -> 0
                | Ok(_) -> n)
    |> async
    |> number

let _r7 =
    (let recursive loop i =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then
                    let _c =
                        await Ashes.Task.fork(async(match await Ashes.Task.sleep(60000) with
                            | Error(_) -> 0
                            | Ok(_) ->
                                let _d =
                                    await Ashes.Task.fork(failing("never"))
                                in 1))
                    in 7
                else loop(i - 1)
    in loop(2))
    |> async
    |> number

let _r8 =
    (let recursive answer i =
        match await Ashes.Task.sleep(0) with
            | Error(_) ->
                await Ashes.Task.fork(async(1))
            | Ok(_) ->
                if i == 0
                then
                    await Ashes.Task.fork(async(match await Ashes.Task.sleep(5) with
                        | Error(_) -> 0
                        | Ok(_) -> 33))
                else answer(i - 1)
    in
        match answer(2) with
            | Error(_) -> 1
            | Ok(joined) ->
                match await Ashes.Task.join(joined) with
                    | Error(_) -> 2
                    | Ok(n) -> n)
    |> async
    |> number

let _r9 =
    (let recursive loop i =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then
                    let _c =
                        await Ashes.Task.fork(failing("boom"))
                    in 7
                else loop(i - 1)
    in
        match await async(loop(3)) with
            | Error(e) ->
                if e == "boom"
                then 100
                else 101
            | Ok(n) -> n)
    |> async
    |> number

let _r10 =
    (match await Ashes.Task.scope(async(let recursive loop i =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then
                    let _c =
                        await Ashes.Task.fork(failing("boom"))
                    in 7
                else loop(i - 1)
    in loop(3))) with
        | Error(e) ->
            if e == "boom"
            then 200
            else 201
        | Ok(n) -> n)
    |> async
    |> number

let _r11 =
    (let _s =
        (let recursive loop i =
            match await Ashes.Task.sleep(0) with
                | Error(_) -> 0
                | Ok(_) ->
                    if i == 0
                    then
                        let _c =
                            await Ashes.Task.fork(failing("boom"))
                        in 7
                    else
                        let _d =
                            await Ashes.Task.fork(child(true)("s" + Ashes.Text.fromInt(i)))
                        in loop(i - 1)
        in
            let n = loop(3)
            in
                let _p = say("spawned " + Ashes.Text.fromInt(n))
// the child outlives the loop: it fails while the body is still running
                in n)
        |> async
        |> Ashes.Task.spawn
    in
        match await Ashes.Task.sleep(60) with
            | Error(_) -> 0
            | Ok(_) -> 300)
    |> async
    |> number

let _r12 =
    (let _c =
        "unawaited"
        |> failing
        |> Ashes.Task.fork
    in 7)
    |> async
    |> number

let _r13 =
    (let recursive loop i =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then 7
                else
                    let _c =
                        "unawaited " + Ashes.Text.fromInt(i)
                        |> failing
                        |> Ashes.Task.fork
                    in loop(i - 1)
    in loop(2))
    |> async
    |> number

Ashes.IO.print("end")
