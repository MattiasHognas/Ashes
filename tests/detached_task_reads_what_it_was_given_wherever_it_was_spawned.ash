// What a detached task was given comes from a match arm, a parameter, the state of a loop that waits or
// does not, another detached task that ends first, or a value the parent goes on using; the task may run
// others (all, race, a scope, one it was handed), and may still wait when the run ends.
// expect: made4!|made5!|Ok found500|made12/through!|Ok 6500|p432!|p43!|p4!|p!|Ok p4321500|q432!|q43!|q4!|q!|Ok q4321500|outer ends made5|made5/inner!|inline made5/innermade5|Ok nested500|made6!|Ok made6500made6|made70a#|made70b#|made70c#|made70e#|relayed|Ok 6500|made80/child!|made80/parent|Ok 6500|Ok over|end
import Ashes.IO
import Ashes.Task
import Ashes.Text
// a match arm's parts
// a parameter of a function, whose call gives its memory back
// a loop's state, a text of its own each round, in a loop that waits and in one that does not
// inside another detached task, which ends first; the text written into the async body itself
// the parent goes on using the value
// tasks that run others: all, race, a scope with a child, a task handed to a function
// still waiting when the run ends
let say text = Ashes.IO.write(text + "|")

let recursive fill n acc =
    if n == 0
    then acc
    else fill(n - 1)("noise" + Ashes.Text.fromInt(n) :: acc)

let recursive size xs acc =
    match xs with
        | [] -> acc
        | _ :: rest -> size(rest)(acc + 1)

let make k = "made" + Ashes.Text.fromInt(k)

let ofText ms m =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> Unit
        | Ok(_) -> say(m + "!"))

let found n =
    if n == 0
    then None
    else Some((make(n), [make(n + 1)]))

let run t =
    say(match Ashes.Task.run(t) with
        | Ok(v) -> "Ok " + v
        | Error(m) -> "Error " + m)

let ended text =
    async(match await Ashes.Task.sleep(100) with
        | Error(_) -> text
        | Ok(_) ->
            text + Ashes.Text.fromInt(size(fill(500)([]))(0)))

let _r1 =
    (let r =
        match found(4) with
            | None -> "none"
            | Some((name, more :: _)) ->
                let _a =
                    name
                    |> ofText(5)
                    |> Ashes.Task.spawn
                in
                    let _b =
                        more
                        |> ofText(15)
                        |> Ashes.Task.spawn
                    in "found"
            | Some(_) -> "other"
    in
        match await ended(r) with
            | Ok(v) -> v
            | Error(e) -> e)
    |> async
    |> run

let through text =
    text + "/through"
    |> ofText(5)
    |> Ashes.Task.spawn

let greeting text =
    (let _u = through(text)
    in Ashes.Text.byteLength(text))

let _r2 =
    (let n =
        12
        |> make
        |> greeting
    in
        match await ended(Ashes.Text.fromInt(n)) with
            | Ok(v) -> v
            | Error(e) -> e)
    |> async
    |> run

let recursive plain i text =
    if i == 0
    then text
    else
        let _u =
            text
            |> ofText(i * 10)
            |> Ashes.Task.spawn
        in plain(i - 1)(text + Ashes.Text.fromInt(i))

let _r3 =
    (let last = plain(4)("p")
    in
        match await ended(last) with
            | Ok(v) -> v
            | Error(e) -> e)
    |> async
    |> run

let _r4 =
    (let recursive loop i text =
        match await Ashes.Task.sleep(0) with
            | Error(_) -> "no"
            | Ok(_) ->
                if i == 0
                then text
                else
                    let _u =
                        text
                        |> ofText(i * 10)
                        |> Ashes.Task.spawn
                    in loop(i - 1)(text + Ashes.Text.fromInt(i))
    in
        let last = loop(4)("q")
        in
            match await ended(last) with
                | Ok(v) -> v
                | Error(e) -> e)
    |> async
    |> run

let outer name =
    async(match await Ashes.Task.sleep(1) with
        | Error(_) -> Unit
        | Ok(_) ->
            let own = name + "/inner"
            in
                let _u =
                    own
                    |> ofText(20)
                    |> Ashes.Task.spawn
                in
                    let _v =
                        (match await Ashes.Task.sleep(30) with
                            | Error(_) -> Unit
                            | Ok(_) -> say("inline " + own + name))
                        |> async
                        |> Ashes.Task.spawn
                    in say("outer ends " + name))

let _r5 =
    (let _u =
        5
        |> make
        |> outer
        |> Ashes.Task.spawn
    in
        match await ended("nested") with
            | Ok(v) -> v
            | Error(e) -> e)
    |> async
    |> run

let _r6 =
    (let name = make(6)
    in
        let _u =
            name
            |> ofText(5)
            |> Ashes.Task.spawn
        in
            match await ended(name) with
                | Ok(v) -> v + name
                | Error(e) -> e)
    |> async
    |> run

let relay task =
    async(match await task with
        | Error(e) -> say(e)
        | Ok(_) -> say("relayed"))

let tagged ms m =
    async(match await Ashes.Task.sleep(ms) with
        | Error(_) -> m
        | Ok(_) ->
            let _s = say(m + "#")
            in m)

let family name =
    async(let _c =
        await Ashes.Task.fork(ofText(5)(name + "/child"))
    in
        match await Ashes.Task.sleep(20) with
            | Error(_) -> Unit
            | Ok(_) -> say(name + "/parent"))

let spawnAll n =
    (let name = make(n)
    in
        let _a =
            [tagged(5)(name + "a"), tagged(15)(name + "b")]
            |> Ashes.Task.all
            |> Ashes.Task.spawn
        in
            let _b =
                [tagged(25)(name + "c"), tagged(500)(name + "d")]
                |> Ashes.Task.race
                |> Ashes.Task.spawn
            in
                let _c =
                    name + "e"
                    |> tagged(35)
                    |> relay
                    |> Ashes.Task.spawn
                in Ashes.Text.byteLength(name))

let _r7 =
    (let n = spawnAll(70)
    in
        match await ended(Ashes.Text.fromInt(n)) with
            | Ok(v) -> v
            | Error(e) -> e)
    |> async
    |> run

let spawnFamily n =
    (let name = make(n)
    in
        let _d =
            name
            |> family
            |> Ashes.Task.spawn
        in Ashes.Text.byteLength(name))

let _r8 =
    (let n = spawnFamily(80)
    in
        match await ended(Ashes.Text.fromInt(n)) with
            | Ok(v) -> v
            | Error(e) -> e)
    |> async
    |> run

let _r9 =
    (let _u =
        9
        |> make
        |> ofText(60000)
        |> Ashes.Task.spawn
    in
        match await Ashes.Task.sleep(5) with
            | Error(_) -> "no"
            | Ok(_) -> "over")
    |> async
    |> run

Ashes.IO.print("end")
