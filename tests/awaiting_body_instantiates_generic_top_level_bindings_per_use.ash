// expect: 36 2.25 3a
let square x = x * x

let pair x = (x, x)

let label n s = Ashes.Text.fromInt(n) + s

match (let slept = await Ashes.Task.sleep(0)
in
    let (n, _) = pair(3)
    in
        let (s, _) = pair("a")
        in
            Ashes.IO.print(Ashes.Text.fromInt(square(6)) + " " + Ashes.Text.fromFloat(square(1.5)) + " " + label(n)(s)))
|> async
|> Ashes.Task.run with
    | Ok(_) -> Unit
    | Error(_) -> Unit
