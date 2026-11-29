// expect: 692 692 892 692
// A suspending task whose body returns a captured string through a let gives its result a copy of
// the capture, so the task frame releases the capture it owns when the task completes.
let build n = Ashes.Text.fromInt(n) + "-tail"

let plain n =
    (let text = build(n)
    in
        async(let u = await Ashes.Task.sleep(0)
        in text))

let rebound n =
    (let text = build(n)
    in
        async(let u = await Ashes.Task.sleep(0)
        in
            let again = text
            in again))

let extended n =
    (let text = build(n)
    in
        async(let u = await Ashes.Task.sleep(0)
        in text + "+x"))

let twice n =
    (let text = build(n)
    in
        async(let u = await Ashes.Task.sleep(0)
        in
            let v = await Ashes.Task.sleep(0)
            in text))

let recursive drain run i acc =
    if i <= 0
    then acc
    else
        match i
        |> run
        |> Ashes.Task.run with
            | Ok(t) -> drain(run)(i - 1)(acc + Ashes.Text.length(t))
            | Error(_e) -> -1

let show n = Ashes.Text.fromInt(n)

Ashes.IO.print(show(drain(plain)(100)(0)) + " " + show(drain(rebound)(100)(0)) + " " + show(drain(extended)(100)(0)) + " " + show(drain(twice)(100)(0)))
