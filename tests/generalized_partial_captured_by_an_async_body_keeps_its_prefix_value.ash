// expect: entered|bound|v=42 v=true
// A generalized partial whose closure holds a counted prefix value is captured by an async body:
// the prefix value stays live until the task has run, and each use in the body has its own type
let render =
    given (prefix) ->
        let _ = Ashes.IO.write("entered|")
        in
            given (value) -> prefix + Ashes.Trait.Show.show(value)

let pick _ = render("v=")

let partial = pick(Unit)

let marker = Ashes.IO.write("bound|")

match (let slept = await Ashes.Task.sleep(0)
in partial(42) + " " + partial(true))
|> async
|> Ashes.Task.run with
    | Ok(v) -> Ashes.IO.print(v)
    | Error(_e) -> Ashes.IO.print("error")
