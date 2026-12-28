// expect: 1092|key3/key3|3|ab7;ab7|key5:5|2184
// `Ashes.Task.task(..)` has no await of its own and is lowered inside the body that awaits it.
import Ashes.Collection.List
import Ashes.IO
import Ashes.Task
import Ashes.Text
type Named =
    | name: Str
    | count: Int

let build (n: Int) = "key" + Ashes.Text.fromInt(n)

let pair (n: Int) = (build(n), "/" + build(n))

let several (n: Int) = [build(n), build(n + 1), build(n + 2)]

let named (n: Int) = Named(name = build(n), count = n)

let ran task other =
    match Ashes.Task.run(task) with
        | Ok(value) -> value
        | Error(_) -> other

let size (n: Int) =
    ran(async(match await Ashes.Task.task(build(n)) with
        | Ok(text) -> Ashes.Text.byteLength(text)
        | Error(_) -> 0))(0)

let joined (n: Int) =
    ran(async(match await Ashes.Task.task(pair(n)) with
        | Ok((first, second)) -> first + second
        | Error(_) -> "error"))("failed")

let counted (n: Int) =
    ran(async(match await Ashes.Task.task(several(n)) with
        | Ok(texts) -> Ashes.Collection.List.length(texts)
        | Error(_) -> 0))(0)

let kept (n: Int) =
    ran(async(let own = "ab" + Ashes.Text.fromInt(n)
    in
        match await Ashes.Task.task(own + ";") with
            | Ok(text) -> text + own
            | Error(_) -> own))("failed")

let record (n: Int) =
    ran(async(match await Ashes.Task.task(named(n)) with
        | Ok(value) -> value.name + ":" + Ashes.Text.fromInt(value.count)
        | Error(_) -> "error"))("failed")

let twice (n: Int) =
    ran(async(match await Ashes.Task.task(build(n)) with
        | Error(_) -> 0
        | Ok(first) ->
            match await Ashes.Task.task(if n > 100
            then build(n)
            else first) with
                | Ok(second) -> Ashes.Text.byteLength(second) + Ashes.Text.byteLength(first)
                | Error(_) -> 0))(0)

let recursive rounds (n: Int) (sum: Int) f =
    if n == 0
    then sum
    else rounds(n - 1)(sum + f(n))(f)

Ashes.IO.print(Ashes.Text.fromInt(rounds(200)(0)(size)) + "|" + joined(3) + "|" + Ashes.Text.fromInt(counted(4)) + "|" + kept(7) + "|" + record(5) + "|" + Ashes.Text.fromInt(rounds(200)(0)(twice)))
