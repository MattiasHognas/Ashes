// A child forked in an async loop outlives the round and the loop, whose parameters and names are
// released before it reads them: the text it was given, one bound in the round, a record, a list, names
// read by an async body written in the loop, and the text of its error.
// expect: one!|one/3!|job?||inline one/3job|one3!|one3/2!|jobone/3?|one/3,|inline one3/2jobone/3|one32!|one32/1!|jobone/3one3/2?|one3/2,one/3,|inline one32/1jobone/3one3/2|Ok five0|Error two.|Error threexxx|end
import Ashes.IO
import Ashes.Task
import Ashes.Text
let say text = Ashes.IO.write(text + "|")

type Job =
    | id: Int
    | name: Str

let recursive sized xs =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + sized(rest)

let child ms m =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> 0
        | Ok(_) ->
            let _p = say(m + "!")
            in 1)

let ofJob ms job =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> 0
        | Ok(_) ->
            let _p = say(job.name + "?")
            in 1)

let ofList ms names =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> 0
        | Ok(_) ->
            let _p =
                names
                |> sized
                |> say
            in 1)

let show t =
    say(match Ashes.Task.run(t) with
        | Ok(m) -> "Ok " + m
        | Error(m) -> "Error " + m)

let _r1 =
    (let recursive loop i name job names =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then i
                else
                    let local = name + "/" + Ashes.Text.fromInt(i)
                    in
                        let at = (3 - i) * 50 + 5
                        in
                            let _a =
                                await Ashes.Task.fork(child(at)(name))
                            in
                                let _b =
                                    await Ashes.Task.fork(child(at + 10)(local))
                                in
                                    let _c =
                                        await Ashes.Task.fork(ofJob(at + 20)(job))
                                    in
                                        let _d =
                                            await Ashes.Task.fork(ofList(at + 30)(names))
                                        in
                                            let _e =
                                                await Ashes.Task.fork(async(match await Ashes.Task.sleep(at + 40) with
                                                    | Error(_) -> 0
                                                    | Ok(_) ->
                                                        let _p = say("inline " + local + job.name)
                                                        in 1))
                                            in loop(i - 1)(name + Ashes.Text.fromInt(i))(Job(id = i, name = job.name + local))(local :: names)
    in
        let n = loop(3)("one")(Job(id = 0, name = "job"))([])
        in
            match await Ashes.Task.sleep(400) with
                | Error(_) -> "no"
                | Ok(_) -> "five" + Ashes.Text.fromInt(n))
    |> async
    |> show

let _r2 =
    (let recursive loop i name =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then i
                else
                    let _c =
                        await Ashes.Task.fork(Ashes.Task.fromResult(Error(name + ".")))
                    in loop(i - 1)(name + "x")
    in
        let n = loop(3)("two")
        in "six" + Ashes.Text.fromInt(n))
    |> async
    |> show

let _r3 =
    (let recursive loop i name =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> 0
            | Ok(_) ->
                if i == 0
                then
                    let _c =
                        await Ashes.Task.fork(Ashes.Task.fromResult(Error(name)))
                    in i
                else loop(i - 1)(name + "x")
    in
        let n = loop(3)("three")
        in "six" + Ashes.Text.fromInt(n))
    |> async
    |> show

Ashes.IO.print("end")
